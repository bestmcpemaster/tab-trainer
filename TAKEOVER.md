# Tab Trainer Takeover Guide

Updated: August 13, 2026

## Project identity

Tab Trainer is a professional training application dedicated to six-string
guitar. Standard guitar numbering is always used: string 1 is high E and
string 6 is low E.

Read `C:\Users\brand\OneDrive\Desktop\ARCHITECTURE.md` before changing the
project. Preserve ownership boundaries, prefer focused vertical changes, and
do not commit unless the user explicitly asks.

## Current repository state

- Branch: `0.5.2`
- Local playback/chord-scoring and tuner-progression milestones have not yet
  been pushed to `origin/0.5.2`.
- Last verified build: 0 errors and 0 warnings.
- Working tree was clean immediately after the latest commit.

## Completed milestones

### Guitar tuner

- Selectable audio input devices
- Live input-level meter driven by `AudioInputService`
- YIN monophonic pitch detection and stable detection filtering
- Seven six-string tuning presets
- Clickable tuning pegs and selected-string highlighting
- Target note and frequency for the selected string
- Tune Up, Tune Down, and In Tune guidance relative to the target string
- Green/yellow tuning-peg feedback and an in-tune chime
- Automatic string sequence from 6 through 1, wrapping back to 6
- Three distinct correct plucks are required before advancing
- A sustained note counts once and must release before another pluck counts

### Playback and practice

- Note highway with correct play-line color timing
- Correct, almost, and wrong note scoring
- Practice Mode that waits for the expected note or chord
- Repeated-note protection so one sustained note cannot satisfy multiple notes
- Polyphonic guitar detection and simultaneous chord scoring
- Per-pitch persistence filtering to reject string-slide false detections
- Static tab overview with scrubbing, playhead, and loop markers
- Loop start, loop end, and loop enable controls

## Available hardware validation

Only one guitar and one amp are currently available. Validation should cover
the two signal paths that can be tested with that rig:

1. Direct amp/USB audio connection to the PC
2. Amp speaker captured through the PC microphone

This is meaningful signal-path coverage, but it is not evidence of compatibility
with different guitars, pickups, interfaces, amplifiers, or microphones. Tune
thresholds for the available rig without claiming broader hardware validation.

### PC microphone test setup

- Select the PC microphone from the Input menu.
- Use a clean amp tone with distortion, reverb, delay, and modulation disabled.
- Keep the amp at a moderate level and approximately 2 to 4 feet from the mic.
- Avoid clipping and unnecessary room noise.
- Test quiet, normal, and loud playing levels.

### Test both signal paths

- Tune strings 6 through 1 using three separate correct plucks per string.
- Confirm one sustained note never advances the tuner more than once.
- Confirm finger slides and handling noise do not qualify as regular notes.
- Score isolated notes, repeated notes, and notes on different strings.
- Score dyads and larger simultaneous chords in Practice Mode.
- Confirm weak chord tones can accumulate across a staggered strum.
- Confirm the tuner and Practice Mode recover after silence.
- Record the selected input, approximate input-meter level, missed notes, and
  false detections for any failure.

## Remaining agenda

1. Push local commits that are ahead of `origin/0.5.2` when requested.
2. Run and document the direct-input and PC-microphone validation above.
3. Adjust detection thresholds only when a repeatable real-input failure is
   identified.
4. Add audio-file song analysis that creates an editable guitar transcription
   and exports it as a Guitar Pro `.gp` file.
5. Add synthesized guitar playback for imported and generated tabs. Playback
   must use the existing transport, speed, seeking, looping, Practice Mode, and
   highway timing rather than creating a separate playback clock.
6. Build a dedicated chord-practice window separate from normal tab playback.
7. Add performance results and coaching feedback for missed, wrong, or muted
   notes.
8. Consider optional wrong-note string feedback only if explicitly requested.
9. Later tutor modes may include scale practice and ear training.

## Song analysis and reference playback direction

- Contain the complete user workflow in a dedicated `TabExtractorWindow`.
- Open the window from a top application-menu item labeled `Tab Extractor...`.
- Keep `TabExtractorWindow` responsible only for workflow presentation and user
  interaction; it must not own decoding, source separation, transcription,
  score construction, Guitar Pro export, or synthesized audio rendering.
- Accept WAV, FLAC, MP3, M4A/AAC, and OGG audio that the user is authorized to
  analyze.
- Normalize supported formats to a shared PCM analysis format.
- Separate guitar from the full mix when an isolated guitar stem is unavailable.
- Infer tempo, measures, pitches, rhythm, tuning, string/fret positions, and
  guitar techniques with confidence ratings.
- Treat generated notation as an editable draft rather than guaranteed-perfect
  tablature.
- Build the result as an alphaTab score and export it with `Gp7Exporter`.
- Provide a synthesized guitar reference so the user can hear the expected tab.
- Use alphaTab/AlphaSynth with a licensed SoundFont for the first playback
  milestone; sound quality can later move to articulation-aware guitar samples.
- Keep synthesized reference playback separate from microphone capture and
  performance evaluation.

### Tab Extractor window workflow

1. Select or drop an authorized audio file.
2. Display file metadata and validate the format.
3. Choose the guitar part or extraction options when needed.
4. Analyze with visible progress and cancellation.
5. Review confidence, tuning, tempo, measures, and the editable draft tab.
6. Preview the result with synthesized guitar playback.
7. Send the draft to Tab Trainer or export it as a Guitar Pro `.gp` file.

## Important product constraints

- Six-string guitar only; do not add generic instrument abstractions.
- Keep the highway flat and rectangular with no perspective or fret guides.
- Do not make strings glow or vibrate for correct notes.
- Keep simultaneous tab notes as individual highway notes.
- Do not force named-chord logic into ordinary tab playback.
- Keep chord practice in its own dedicated experience.
- `AudioInputService` owns capture only.
- Detection services own pitch detection and filtering.
- `TunerViewModel` owns tuner state and tuning decisions.
- `PerformanceEvaluator` owns expected-versus-detected scoring.
- Controls own presentation and interaction, not audio or scoring logic.

## Milestone workflow

Before implementing a change:

1. Inspect the current repository and read the architecture guide.
2. Identify the existing owner of the responsibility.
3. Prefer the smallest focused implementation.
4. Preserve unrelated behavior.
5. Build and run the relevant regression checks.
6. Report changed files, ownership decisions, build errors, and warnings.
7. Commit or push only when the user explicitly asks.
