"""High-accuracy local guitar transcription bridge for Tab Trainer."""

from __future__ import annotations

import argparse
from dataclasses import dataclass
import json
import math
import os
import pathlib
import re
import shutil
import statistics
import subprocess
import sys
import tempfile
import threading
import time
from typing import Iterable, Optional


GUITAR_MINIMUM_FREQUENCY = 82.0
GUITAR_MAXIMUM_FREQUENCY = 1320.0
PHRASE_SECONDS = 8.0
STRING_OPEN_MIDI_LOW_TO_HIGH = (40, 45, 50, 55, 59, 64)

# Different settings recover different playing styles. Inference is performed
# once per audio source; these inexpensive profiles only decode its output.
DECODE_PROFILES = (
    ("fast-sensitive", 0.35, 0.22, 40.0, True),
    ("fast-balanced", 0.43, 0.27, 55.0, True),
    ("balanced", 0.50, 0.31, 75.0, True),
    ("clean", 0.58, 0.36, 90.0, True),
    ("strict", 0.66, 0.42, 115.0, False),
    ("sustain", 0.48, 0.24, 130.0, False),
)

PROGRESS_PREFIX = "TABTRAINER_PROGRESS "
_progress_started = time.monotonic()
_last_progress_fraction = 0.0


def emit_progress(
    fraction: float,
    stage: str,
    detail: str = "",
    completed: Optional[int] = None,
    total: Optional[int] = None,
    process_id: Optional[int] = None,
) -> None:
    """Emit one machine-readable, monotonic progress event to the WPF host."""

    global _last_progress_fraction
    fraction = max(_last_progress_fraction, clamp(fraction))
    _last_progress_fraction = fraction
    payload = {
        "fraction": fraction,
        "stage": stage,
        "detail": detail,
        "completed": completed,
        "total": total,
        "processId": process_id or os.getpid(),
        "elapsedSeconds": time.monotonic() - _progress_started,
    }
    print(PROGRESS_PREFIX + json.dumps(payload, separators=(",", ":")), flush=True)


@dataclass(frozen=True)
class PitchEvent:
    source: str
    profile: str
    start: float
    end: float
    midi: int
    activation: float
    onset_activation: float
    bends: tuple[float, ...]

    @property
    def pass_key(self) -> tuple[str, str]:
        return self.source, self.profile


@dataclass
class ConsensusNote:
    start: float
    end: float
    midi: int
    evidence: float
    activation: float
    onset_evidence: float
    duration_evidence: float
    pass_support: float
    source_agreement: float
    bends: list[float]
    string_number: Optional[int] = None
    fret: Optional[int] = None
    guitar_model_evidence: float = 0.0


@dataclass(frozen=True)
class TabEvent:
    start: float
    end: float
    midi: int
    string_number: int
    fret: int
    confidence: float


def clamp(value: float, minimum: float = 0.0, maximum: float = 1.0) -> float:
    return max(minimum, min(maximum, value))


def check_runtime() -> int:
    try:
        import basic_pitch  # noqa: F401
        import demucs  # noqa: F401
        import librosa  # noqa: F401
        import onnxruntime  # noqa: F401
    except Exception as exception:
        print(json.dumps({"available": False, "message": str(exception)}))
        return 2

    tabcnn_path = find_tabcnn_model()
    print(
        json.dumps(
            {
                "available": True,
                "tabCnnAvailable": tabcnn_path is not None,
                "message": (
                    "Demucs, Basic Pitch, and guitar TabCNN are available"
                    if tabcnn_path is not None
                    else "Demucs and Basic Pitch are available"
                ),
            }
        )
    )
    return 0


def find_tabcnn_model() -> Optional[pathlib.Path]:
    local_app_data = os.environ.get("LOCALAPPDATA")
    if not local_app_data:
        return None

    model_path = (
        pathlib.Path(local_app_data)
        / "TabTrainer"
        / "Models"
        / "TabCnn"
        / "tabcnn-gpfx.onnx"
    )
    return model_path if model_path.is_file() else None


def serialize_pitch_bends(pitch_bends) -> tuple[float, ...]:
    if pitch_bends is None:
        return ()

    # Basic Pitch contour values are in thirds of one semitone.
    return tuple(float(value) / 3.0 for value in pitch_bends)


def prepare_demucs_input(
    input_path: pathlib.Path,
    temp_root: pathlib.Path,
) -> pathlib.Path:
    """Avoid Demucs' in-place channel expansion failure for mono audio."""

    try:
        import soundfile

        audio, sample_rate = soundfile.read(
            str(input_path),
            always_2d=True,
            dtype="float32",
        )

        if audio.shape[1] != 1:
            return input_path

        stereo_input = temp_root / "demucs-stereo-input.wav"
        soundfile.write(
            str(stereo_input),
            audio.repeat(2, axis=1),
            sample_rate,
            subtype="FLOAT",
        )
        return stereo_input
    except Exception:
        # Demucs can decode formats unsupported by libsndfile itself. In that
        # case, preserve its normal input path and let it report any problem.
        return input_path


def separate_guitar(
    input_path: pathlib.Path,
    output_path: pathlib.Path,
    temp_root: pathlib.Path,
) -> pathlib.Path:
    emit_progress(0.02, "Preparing guitar separation", input_path.name)
    stem_root = temp_root / "stems"
    demucs_input_path = prepare_demucs_input(input_path, temp_root)
    command = [
        sys.executable,
        "-m",
        "demucs.separate",
        "-n",
        "htdemucs_6s",
        "--two-stems",
        "guitar",
        "--shifts",
        "2",
        "--overlap",
        "0.50",
        "--float32",
        "--out",
        str(stem_root),
        str(demucs_input_path),
    ]

    process = subprocess.Popen(
        command,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        bufsize=1,
    )
    output_fragments: list[str] = []
    demucs_state = {"percent": 0}

    def read_demucs_output() -> None:
        if process.stdout is None:
            return

        characters: list[str] = []
        while True:
            character = process.stdout.read(1)
            if character == "":
                break
            if character not in ("\r", "\n"):
                characters.append(character)
                continue

            line = "".join(characters).strip()
            characters.clear()
            if not line:
                continue
            output_fragments.append(line)
            percentage = re.search(r"(?<!\d)(\d{1,3})%", line)
            if percentage:
                demucs_state["percent"] = min(100, int(percentage.group(1)))

        trailing = "".join(characters).strip()
        if trailing:
            output_fragments.append(trailing)

    reader = threading.Thread(target=read_demucs_output, daemon=True)
    reader.start()
    while process.poll() is None:
        reported_percent = demucs_state["percent"]
        emit_progress(
            0.03 + 0.31 * reported_percent / 100.0,
            "Separating guitar from the mix",
            (
                f"Demucs reported {reported_percent}%"
                if reported_percent > 0
                else "Demucs is loading the separation model"
            ),
            reported_percent,
            100,
            process.pid,
        )
        reader.join(timeout=0.5)

    reader.join(timeout=2.0)
    if process.returncode != 0:
        detail = "\n".join(output_fragments).strip()
        raise RuntimeError("Demucs guitar separation failed. " + detail[-1600:])

    guitar_candidates = list(stem_root.rglob("guitar.wav"))
    if not guitar_candidates:
        raise RuntimeError("Demucs did not create a guitar stem.")

    guitar_stem_path = output_path.parent / "guitar-stem.wav"
    shutil.copyfile(guitar_candidates[0], guitar_stem_path)
    emit_progress(
        0.35,
        "Guitar separation complete",
        guitar_stem_path.name,
        100,
        100,
    )
    return guitar_stem_path


def run_basic_pitch_inference(
    source_name: str,
    audio_path: pathlib.Path,
    model,
    first_fraction: float,
    last_fraction: float,
):
    """Basic Pitch inference with exact audio-window progress reporting."""

    import numpy as np
    from basic_pitch.constants import AUDIO_N_SAMPLES, FFT_HOP
    from basic_pitch.inference import get_audio_input, unwrap_output

    overlapping_frames = 30
    overlap_length = overlapping_frames * FFT_HOP
    hop_size = AUDIO_N_SAMPLES - overlap_length
    output = {"note": [], "onset": [], "contour": []}
    original_length = 0
    completed_windows = 0
    total_windows = 1

    emit_progress(
        first_fraction,
        f"Analyzing {source_name} audio",
        "Loading audio windows for Basic Pitch",
        0,
        total_windows,
    )

    for audio_window, _, original_length in get_audio_input(
        audio_path,
        overlap_length,
        hop_size,
    ):
        if completed_windows == 0:
            padded_length = original_length + overlap_length // 2
            total_windows = max(1, math.ceil(padded_length / hop_size))

        current_fraction = first_fraction + (
            last_fraction - first_fraction
        ) * completed_windows / total_windows
        prediction_result: dict[str, object] = {}
        prediction_failure: list[BaseException] = []

        def predict_window() -> None:
            try:
                prediction_result.update(model.predict(audio_window))
            except BaseException as exception:
                prediction_failure.append(exception)

        prediction_worker = threading.Thread(
            target=predict_window,
            daemon=True,
        )
        prediction_worker.start()
        while prediction_worker.is_alive():
            emit_progress(
                current_fraction,
                f"Analyzing {source_name} audio",
                (
                    f"Computing Basic Pitch window "
                    f"{completed_windows + 1} of {total_windows}"
                ),
                completed_windows,
                total_windows,
            )
            prediction_worker.join(timeout=0.5)

        if prediction_failure:
            raise prediction_failure[0]

        prediction = prediction_result
        for key, value in prediction.items():
            output[key].append(value)

        completed_windows += 1
        fraction = first_fraction + (
            last_fraction - first_fraction
        ) * completed_windows / total_windows
        emit_progress(
            fraction,
            f"Analyzing {source_name} audio",
            f"Basic Pitch window {completed_windows} of {total_windows}",
            completed_windows,
            total_windows,
        )

    if completed_windows == 0:
        raise RuntimeError(f"Basic Pitch found no audio windows in {source_name}.")

    return {
        key: unwrap_output(
            np.concatenate(output[key]),
            original_length,
            overlapping_frames,
        )
        for key in output
    }


def decode_basic_pitch_source(
    source_name: str,
    audio_path: pathlib.Path,
    model,
    inference_first_fraction: float,
    inference_last_fraction: float,
    decode_last_fraction: float,
) -> list[PitchEvent]:
    import numpy as np
    from basic_pitch.constants import AUDIO_SAMPLE_RATE, FFT_HOP
    from basic_pitch.note_creation import model_output_to_notes

    model_output = run_basic_pitch_inference(
        source_name,
        audio_path,
        model,
        inference_first_fraction,
        inference_last_fraction,
    )
    decoded: list[PitchEvent] = []

    for profile_index, (
        profile_name,
        onset_threshold,
        frame_threshold,
        minimum_length_ms,
        melodia_trick,
    ) in enumerate(DECODE_PROFILES, start=1):
        minimum_frames = int(
            round(minimum_length_ms / 1000.0 * (AUDIO_SAMPLE_RATE / FFT_HOP))
        )
        _, note_events = model_output_to_notes(
            model_output,
            onset_thresh=onset_threshold,
            frame_thresh=frame_threshold,
            min_note_len=minimum_frames,
            min_freq=GUITAR_MINIMUM_FREQUENCY,
            max_freq=GUITAR_MAXIMUM_FREQUENCY,
            include_pitch_bends=True,
            multiple_pitch_bends=True,
            melodia_trick=melodia_trick,
        )

        for event in note_events:
            if len(event) < 4:
                continue

            start_time, end_time, midi_note, amplitude = event[:4]
            midi_note = int(midi_note)
            if midi_note < 40 or midi_note > 88:
                continue

            pitch_bends = event[4] if len(event) >= 5 else None
            onset_frame = int(
                round(float(start_time) * AUDIO_SAMPLE_RATE / FFT_HOP)
            )
            pitch_index = midi_note - 21
            first_frame = max(0, onset_frame - 2)
            last_frame = min(
                model_output["onset"].shape[0],
                onset_frame + 3,
            )
            onset_activation = 0.0
            if (
                0 <= pitch_index < model_output["onset"].shape[1]
                and last_frame > first_frame
            ):
                onset_activation = float(
                    np.max(
                        model_output["onset"][
                            first_frame:last_frame,
                            pitch_index,
                        ]
                    )
                )

            decoded.append(
                PitchEvent(
                    source=source_name,
                    profile=profile_name,
                    start=max(0.0, float(start_time)),
                    end=max(float(start_time) + 0.025, float(end_time)),
                    midi=midi_note,
                    activation=clamp(float(amplitude)),
                    onset_activation=clamp(onset_activation),
                    bends=serialize_pitch_bends(pitch_bends),
                )
            )

        emit_progress(
            inference_last_fraction
            + (decode_last_fraction - inference_last_fraction)
            * profile_index
            / len(DECODE_PROFILES),
            f"Decoding {source_name} notes",
            f"Threshold profile {profile_index} of {len(DECODE_PROFILES)}",
            profile_index,
            len(DECODE_PROFILES),
        )

    return decoded


def median_absolute_deviation(values: Iterable[float]) -> float:
    values = list(values)
    if not values:
        return 0.0
    center = statistics.median(values)
    return statistics.median(abs(value - center) for value in values)


def cluster_pitch_events(events: Iterable[PitchEvent]) -> list[list[PitchEvent]]:
    clusters: list[list[PitchEvent]] = []

    for event in sorted(events, key=lambda value: (value.start, value.midi)):
        best_cluster = None
        best_distance = math.inf

        for cluster in clusters:
            if cluster[0].midi != event.midi:
                continue
            if event.pass_key in {item.pass_key for item in cluster}:
                continue

            center_start = statistics.median(item.start for item in cluster)
            distance = abs(event.start - center_start)
            if distance <= 0.075 and distance < best_distance:
                best_cluster = cluster
                best_distance = distance

        if best_cluster is None:
            clusters.append([event])
        else:
            best_cluster.append(event)

    return clusters


def build_basic_pitch_consensus(
    events: Iterable[PitchEvent],
) -> list[ConsensusNote]:
    notes: list[ConsensusNote] = []
    profile_count = float(len(DECODE_PROFILES))

    for cluster in cluster_pitch_events(events):
        unique_passes = {event.pass_key for event in cluster}
        source_support = {
            source: len(
                {
                    event.profile
                    for event in cluster
                    if event.source == source
                }
            )
            / profile_count
            for source in ("direct", "stem")
        }
        maximum_support = max(source_support.values())
        source_agreement = (
            1.0
            if source_support["direct"] > 0.0
            and source_support["stem"] > 0.0
            else 0.0
        )
        activation = statistics.median(event.activation for event in cluster)
        activation_evidence = clamp((activation - 0.22) / 0.48)
        onset_activation = max(event.onset_activation for event in cluster)
        start_spread = median_absolute_deviation(event.start for event in cluster)
        timing_consistency = 1.0 - clamp(start_spread / 0.070)
        durations = [event.end - event.start for event in cluster]
        duration = statistics.median(durations)
        duration_spread = median_absolute_deviation(durations)
        duration_consistency = 1.0 - clamp(
            duration_spread / max(0.10, duration * 0.55)
        )
        onset_evidence = clamp(
            onset_activation * 0.55 + timing_consistency * 0.45
        )
        evidence = clamp(
            maximum_support * 0.38
            + activation_evidence * 0.22
            + onset_evidence * 0.18
            + duration_consistency * 0.10
            + source_agreement * 0.12
        )

        # Require repeatability. A single exceptional activation can survive,
        # but isolated low-energy events are usually separation harmonics.
        if len(unique_passes) < 2 and activation < 0.72:
            continue
        if evidence < (0.48 if source_agreement else 0.55):
            continue

        bend_mins = [min(event.bends) for event in cluster if event.bends]
        bend_maxes = [max(event.bends) for event in cluster if event.bends]
        bends: list[float] = []
        if bend_mins and bend_maxes:
            bends = [statistics.median(bend_mins), statistics.median(bend_maxes)]

        notes.append(
            ConsensusNote(
                start=statistics.median(event.start for event in cluster),
                end=max(
                    statistics.median(event.end for event in cluster),
                    statistics.median(event.start for event in cluster) + 0.04,
                ),
                midi=cluster[0].midi,
                evidence=evidence,
                activation=activation,
                onset_evidence=onset_evidence,
                duration_evidence=duration_consistency,
                pass_support=maximum_support,
                source_agreement=source_agreement,
                bends=bends,
            )
        )

    return remove_harmonic_artifacts(notes)


def remove_harmonic_artifacts(
    notes: Iterable[ConsensusNote],
) -> list[ConsensusNote]:
    notes = list(notes)
    removed: set[int] = set()
    harmonic_intervals = {12, 19, 24, 28, 31}

    for high_index, high in enumerate(notes):
        for low_index, low in enumerate(notes):
            if high_index == low_index or high.midi <= low.midi:
                continue
            if high.midi - low.midi not in harmonic_intervals:
                continue
            if abs(high.start - low.start) > 0.055:
                continue
            if high.evidence >= low.evidence * 0.94:
                continue
            if high.activation >= low.activation * 0.90:
                continue
            if high.end - high.start > (low.end - low.start) * 0.90:
                continue

            removed.add(high_index)
            break

    return [note for index, note in enumerate(notes) if index not in removed]


def run_tabcnn(audio_path: pathlib.Path) -> list[TabEvent]:
    model_path = find_tabcnn_model()
    if model_path is None:
        emit_progress(0.95, "Guitar fingering model", "TabCNN is not installed")
        return []

    import librosa
    import numpy as np
    import onnxruntime

    sample_rate = 22050
    hop_length = 512
    emit_progress(0.88, "Preparing guitar fingering model", "Loading guitar stem")
    audio, _ = librosa.load(str(audio_path), sr=sample_rate, mono=True)
    if audio.size < hop_length or float(np.max(np.abs(audio))) < 1e-5:
        return []

    emit_progress(0.89, "Preparing guitar fingering model", "Calculating CQT features")
    cqt = np.abs(
        librosa.cqt(
            audio,
            sr=sample_rate,
            hop_length=hop_length,
            n_bins=192,
            bins_per_octave=24,
            fmin=32.70319566257483,
        )
    )
    features = librosa.amplitude_to_db(cqt, ref=np.max)
    feature_range = float(features.max() - features.min())
    features = (features - features.min()) / max(feature_range, 1e-9)
    frame_features = np.swapaxes(features, 0, 1).astype(np.float32)
    padded = np.pad(frame_features, ((4, 4), (0, 0)), mode="constant")

    session = onnxruntime.InferenceSession(
        str(model_path),
        providers=["CPUExecutionProvider"],
    )
    output_batches = []
    batch_size = 384
    total_batches = max(1, math.ceil(len(frame_features) / batch_size))

    for batch_index, first in enumerate(
        range(0, len(frame_features), batch_size),
        start=1,
    ):
        last = min(len(frame_features), first + batch_size)
        windows = np.stack(
            [padded[index : index + 9].T for index in range(first, last)]
        )[..., np.newaxis].astype(np.float32)
        emit_progress(
            0.90 + 0.05 * (batch_index - 1) / total_batches,
            "Running guitar fingering model",
            f"Computing TabCNN batch {batch_index} of {total_batches}",
            batch_index - 1,
            total_batches,
        )
        output_batches.append(session.run(["output"], {"input": windows})[0])
        emit_progress(
            0.90 + 0.05 * batch_index / total_batches,
            "Running guitar fingering model",
            f"TabCNN batch {batch_index} of {total_batches}",
            batch_index,
            total_batches,
        )

    log_probabilities = np.concatenate(output_batches, axis=0)
    probabilities = np.exp(log_probabilities)
    smoothed = probabilities.copy()
    if len(probabilities) >= 3:
        smoothed[1:-1] = (
            probabilities[:-2]
            + probabilities[1:-1]
            + probabilities[2:]
        ) / 3.0

    tab_events: list[TabEvent] = []
    frame_seconds = hop_length / sample_rate

    for model_string in range(6):
        states = np.argmax(smoothed[:, model_string, :], axis=1)
        index = 0

        while index < len(states):
            state = int(states[index])
            state_probability = float(smoothed[index, model_string, state])
            silence_probability = float(smoothed[index, model_string, 0])
            if (
                state == 0
                or state_probability < 0.46
                or state_probability < silence_probability + 0.04
            ):
                index += 1
                continue

            first = index
            probabilities_for_event = []
            gap = 0
            index += 1

            while index < len(states):
                current_state = int(states[index])
                current_probability = float(
                    smoothed[index, model_string, state]
                )
                if current_state == state and current_probability >= 0.35:
                    probabilities_for_event.append(current_probability)
                    gap = 0
                    index += 1
                    continue
                if gap < 2 and current_probability >= 0.28:
                    probabilities_for_event.append(current_probability)
                    gap += 1
                    index += 1
                    continue
                break

            last = max(first + 1, index - gap)
            frame_count = last - first
            if frame_count < 2:
                continue

            fret = state - 1
            string_number = 6 - model_string
            midi = STRING_OPEN_MIDI_LOW_TO_HIGH[model_string] + fret
            mean_probability = statistics.mean(
                probabilities_for_event or [state_probability]
            )
            persistence = clamp(frame_count / 5.0)
            confidence = clamp(mean_probability * 0.82 + persistence * 0.18)

            tab_events.append(
                TabEvent(
                    start=first * frame_seconds,
                    end=max((last + 1) * frame_seconds, (first + 2) * frame_seconds),
                    midi=midi,
                    string_number=string_number,
                    fret=fret,
                    confidence=confidence,
                )
            )

    return tab_events


def fuse_guitar_model(
    pitch_notes: Iterable[ConsensusNote],
    tab_events: Iterable[TabEvent],
) -> list[ConsensusNote]:
    pitch_notes = list(pitch_notes)
    tab_events = list(tab_events)
    used_tab_indexes: set[int] = set()
    fused: list[ConsensusNote] = []

    for note in pitch_notes:
        matches = [
            (index, tab)
            for index, tab in enumerate(tab_events)
            if index not in used_tab_indexes
            and tab.midi == note.midi
            and (
                abs(tab.start - note.start) <= 0.105
                or (
                    note.start >= tab.start - 0.04
                    and note.start <= tab.end + 0.04
                )
            )
        ]

        if matches:
            match_index, match = max(
                matches,
                key=lambda item: item[1].confidence
                - abs(item[1].start - note.start),
            )
            used_tab_indexes.add(match_index)
            note.start = max(0.0, note.start * 0.78 + match.start * 0.22)
            note.end = max(
                note.start + 0.04,
                note.end * 0.74 + match.end * 0.26,
            )
            note.string_number = match.string_number
            note.fret = match.fret
            note.guitar_model_evidence = match.confidence
            note.evidence = clamp(
                0.34
                + note.evidence * 0.39
                + match.confidence * 0.22
                + note.source_agreement * 0.05
            )
            fused.append(note)
        elif note.evidence >= 0.58:
            # Consensus-only events remain useful for frets above TabCNN's
            # nineteenth-fret ceiling and for difficult effects.
            note.evidence = clamp(0.38 + note.evidence * 0.62)
            fused.append(note)

    for index, tab in enumerate(tab_events):
        if index in used_tab_indexes or tab.confidence < 0.78:
            continue

        overlaps_existing_pitch = any(
            note.midi == tab.midi
            and min(note.end, tab.end) - max(note.start, tab.start)
            >= 0.20 * min(note.end - note.start, tab.end - tab.start)
            for note in fused
        )
        if overlaps_existing_pitch:
            continue

        fused.append(
            ConsensusNote(
                start=tab.start,
                end=tab.end,
                midi=tab.midi,
                evidence=clamp(0.35 + tab.confidence * 0.65),
                activation=tab.confidence,
                onset_evidence=tab.confidence * 0.78,
                duration_evidence=tab.confidence,
                pass_support=0.0,
                source_agreement=0.0,
                bends=[],
                string_number=tab.string_number,
                fret=tab.fret,
                guitar_model_evidence=tab.confidence,
            )
        )

    return deduplicate_fused_notes(remove_harmonic_artifacts(fused))


def deduplicate_fused_notes(
    notes: Iterable[ConsensusNote],
) -> list[ConsensusNote]:
    output: list[ConsensusNote] = []

    for note in sorted(notes, key=lambda value: (value.start, -value.evidence)):
        duplicate = next(
            (
                existing
                for existing in output
                if existing.midi == note.midi
                and abs(existing.start - note.start) <= 0.055
            ),
            None,
        )
        if duplicate is None:
            output.append(note)
            continue

        if note.evidence > duplicate.evidence:
            output.remove(duplicate)
            output.append(note)

    ordered = sorted(output, key=lambda value: (value.start, -value.midi))
    filtered: list[ConsensusNote] = []
    harmonic_intervals = {12, 19, 24, 28, 31}

    for note in ordered:
        previous_same_pitch = next(
            (
                previous
                for previous in reversed(filtered)
                if previous.midi == note.midi
                and note.start - previous.end <= 1.10
            ),
            None,
        )
        is_weak_tail_retrigger = (
            previous_same_pitch is not None
            and note.end - note.start < 0.22
            and note.onset_evidence < 0.58
            and note.guitar_model_evidence < 0.65
            and previous_same_pitch.evidence >= note.evidence * 0.88
        )
        previous_fundamental = next(
            (
                previous
                for previous in reversed(filtered)
                if note.midi - previous.midi in harmonic_intervals
                and note.start > previous.start + 0.07
                and note.start <= previous.end + 0.20
                and note.start - previous.start <= 1.20
            ),
            None,
        )
        is_weak_harmonic_tail = (
            previous_fundamental is not None
            and note.end - note.start < 0.28
            and note.onset_evidence < 0.62
            and note.guitar_model_evidence < 0.68
            and previous_fundamental.evidence >= note.evidence * 0.98
            and note.pass_support <= previous_fundamental.pass_support + 0.15
        )

        if not is_weak_tail_retrigger and not is_weak_harmonic_tail:
            filtered.append(note)

    return filtered


def serialize_note(note: ConsensusNote) -> dict:
    confidence = clamp(note.evidence)
    return {
        "startTimeSeconds": note.start,
        "durationSeconds": max(0.04, note.end - note.start),
        "midiNote": note.midi,
        "confidence": confidence,
        "detectionEvidence": confidence,
        "onsetEvidence": clamp(note.onset_evidence),
        "durationEvidence": clamp(note.duration_evidence),
        "passSupport": clamp(note.pass_support),
        "sourceAgreement": clamp(note.source_agreement),
        "guitarModelEvidence": clamp(note.guitar_model_evidence),
        "pitchBendSemitones": note.bends,
        "stringNumber": note.string_number,
        "fret": note.fret,
        "phraseIndex": int(note.start // PHRASE_SECONDS),
    }


def run_self_test() -> int:
    events: list[PitchEvent] = []

    def add_consensus_event(
        start: float,
        duration: float,
        midi: int,
        activation: float = 0.78,
        onset: float = 0.82,
        bends: tuple[float, ...] = (),
        profile_limit: int = 4,
    ) -> None:
        for source_offset, source in enumerate(("direct", "stem")):
            for profile_offset, profile in enumerate(
                DECODE_PROFILES[:profile_limit]
            ):
                jitter = (source_offset * 2 + profile_offset - 2) * 0.002
                events.append(
                    PitchEvent(
                        source,
                        profile[0],
                        start + jitter,
                        start + duration + jitter,
                        midi,
                        activation,
                        onset,
                        bends,
                    )
                )

    # Two rapid repeated notes must not collapse into one event.
    add_consensus_event(0.00, 0.10, 64)
    add_consensus_event(0.125, 0.10, 64)

    # A three-note chord must remain polyphonic.
    for midi in (55, 59, 64):
        add_consensus_event(0.50, 0.45, midi)

    # A weaker, short octave harmonic should be removed.
    add_consensus_event(1.20, 0.70, 57, 0.82, 0.85)
    add_consensus_event(1.20, 0.22, 69, 0.43, 0.55, profile_limit=3)

    # Continuous positive contour evidence must survive serialization.
    add_consensus_event(2.10, 0.55, 62, 0.80, 0.78, (-0.05, 1.0))

    consensus = build_basic_pitch_consensus(events)
    repeated_count = sum(
        1 for note in consensus if note.midi == 64 and note.start < 0.30
    )
    chord_pitches = {
        note.midi for note in consensus if 0.42 <= note.start <= 0.60
    }
    harmonic_removed = not any(
        note.midi == 69 and 1.10 <= note.start <= 1.30
        for note in consensus
    )
    bend_preserved = any(
        note.midi == 62 and max(note.bends or [0.0]) >= 0.9
        for note in consensus
    )

    tab_events = [
        TabEvent(0.50, 0.95, 55, 4, 5, 0.88),
        TabEvent(0.50, 0.95, 59, 3, 9, 0.86),
        TabEvent(0.50, 0.95, 64, 2, 5, 0.90),
    ]
    fused = fuse_guitar_model(consensus, tab_events)
    chord_assignments = [
        note
        for note in fused
        if 0.42 <= note.start <= 0.60
        and note.string_number is not None
    ]

    tail_filter_input = [
        ConsensusNote(
            3.00,
            3.70,
            57,
            0.86,
            0.82,
            0.84,
            0.90,
            0.72,
            1.0,
            [],
        ),
        ConsensusNote(
            3.24,
            3.40,
            69,
            0.70,
            0.48,
            0.42,
            0.55,
            0.58,
            1.0,
            [],
        ),
        ConsensusNote(
            3.48,
            3.68,
            70,
            0.80,
            0.78,
            0.82,
            0.72,
            0.62,
            1.0,
            [],
        ),
    ]
    tail_filtered = deduplicate_fused_notes(tail_filter_input)
    weak_harmonic_tail_removed = not any(
        note.midi == 69 for note in tail_filtered
    )
    strong_new_pitch_preserved = any(
        note.midi == 70 for note in tail_filtered
    )

    passed = (
        repeated_count == 2
        and chord_pitches == {55, 59, 64}
        and harmonic_removed
        and bend_preserved
        and len(chord_assignments) == 3
        and weak_harmonic_tail_removed
        and strong_new_pitch_preserved
    )
    print(
        json.dumps(
            {
                "passed": passed,
                "repeatedCount": repeated_count,
                "chordPitches": sorted(chord_pitches),
                "harmonicRemoved": harmonic_removed,
                "bendPreserved": bend_preserved,
                "assignedChordNotes": len(chord_assignments),
                "weakHarmonicTailRemoved": weak_harmonic_tail_removed,
                "strongNewPitchPreserved": strong_new_pitch_preserved,
            }
        )
    )
    return 0 if passed else 1


def run_progress_self_test() -> int:
    emit_progress(0.10, "Progress protocol test", "Starting", 0, 2)
    time.sleep(0.05)
    emit_progress(0.55, "Progress protocol test", "Halfway", 1, 2)
    time.sleep(0.05)
    emit_progress(1.0, "Progress protocol test", "Complete", 2, 2)
    return 0


def analyze(input_path: pathlib.Path, output_path: pathlib.Path) -> int:
    from basic_pitch import ICASSP_2022_MODEL_PATH
    from basic_pitch.inference import Model

    emit_progress(0.01, "Starting High Accuracy analysis", input_path.name)
    with tempfile.TemporaryDirectory(prefix="tabtrainer-guitar-ai-") as temp:
        temp_root = pathlib.Path(temp)
        guitar_stem_path = separate_guitar(input_path, output_path, temp_root)
        emit_progress(0.36, "Loading pitch model", "Basic Pitch ICASSP 2022")
        model = Model(ICASSP_2022_MODEL_PATH)
        pitch_events: list[PitchEvent] = []
        source_failures: list[str] = []

        for (
            source_name,
            source_path,
            inference_first,
            inference_last,
            decode_last,
        ) in (
            ("direct", input_path, 0.38, 0.56, 0.60),
            ("stem", guitar_stem_path, 0.61, 0.81, 0.86),
        ):
            try:
                pitch_events.extend(
                    decode_basic_pitch_source(
                        source_name,
                        source_path,
                        model,
                        inference_first,
                        inference_last,
                        decode_last,
                    )
                )
            except Exception as exception:
                source_failures.append(f"{source_name}: {exception}")

        if not pitch_events:
            raise RuntimeError(
                "Basic Pitch could not analyze either audio source. "
                + "; ".join(source_failures)
            )

        emit_progress(
            0.87,
            "Building multi-pass note consensus",
            f"Comparing {len(pitch_events)} candidate events",
        )
        pitch_consensus = build_basic_pitch_consensus(pitch_events)
        tab_events = run_tabcnn(guitar_stem_path)
        emit_progress(
            0.97,
            "Fusing pitch and fingering results",
            (
                f"{len(pitch_consensus)} pitch notes and "
                f"{len(tab_events)} fingering events"
            ),
        )
        fused_notes = fuse_guitar_model(pitch_consensus, tab_events)

        emit_progress(
            0.99,
            "Writing transcription result",
            f"Serializing {len(fused_notes)} notes",
        )
        output_path.parent.mkdir(parents=True, exist_ok=True)
        output_path.write_text(
            json.dumps(
                {
                    "engine": (
                        "Demucs dual-source multipass Basic Pitch + "
                        "electric-guitar TabCNN phrase consensus"
                    ),
                    "guitarStemFileName": guitar_stem_path.name,
                    "directAndStemPassCount": len(DECODE_PROFILES) * 2,
                    "guitarSpecificModelUsed": bool(tab_events),
                    "sourceWarnings": source_failures,
                    "notes": [serialize_note(note) for note in fused_notes],
                }
            ),
            encoding="utf-8",
        )

    emit_progress(1.0, "AI transcription complete", output_path.name)
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--progress-self-test", action="store_true")
    parser.add_argument("--input")
    parser.add_argument("--output")
    arguments = parser.parse_args()

    if arguments.check:
        return check_runtime()

    if arguments.self_test:
        return run_self_test()

    if arguments.progress_self_test:
        return run_progress_self_test()

    if not arguments.input or not arguments.output:
        parser.error("--input and --output are required for analysis")

    try:
        return analyze(
            pathlib.Path(arguments.input).resolve(),
            pathlib.Path(arguments.output).resolve(),
        )
    except Exception as exception:
        print(str(exception), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
