# Tab Trainer Takeover Guide

Updated: August 15, 2026

## Project identity

Tab Trainer is a professional training application dedicated to six-string
guitar. Standard guitar numbering is always used: string 1 is high E and
string 6 is low E.

Read `C:\Users\brand\OneDrive\Desktop\ARCHITECTURE.md` before changing the
project. Preserve ownership boundaries, prefer focused vertical changes, and
do not commit unless the user explicitly asks.

## Current repository state

- Branch: `0.5.2`
- Local `0.5.2` is five commits ahead of `origin/0.5.2`.
- The complete Tab Extractor vertical slice was committed as `309f0bf`.
- Main-trainer real-guitar reference playback is implemented in the working
  tree but has not been committed.
- Last verified build: 0 errors and 0 warnings. The timing regression reports
  the intended 100 BPM, aligns all 20 expected attacks at 14.6 ms mean error,
  and passes straight, triplet/swing, and unquantized timing checks. The
  listen-back regression passes an identical source/render pair at 98.1%
  whole-song, 98.0% minimum-note, and 98.2% minimum-silence confidence, while
  correctly rejecting both a wrong pitch and a missing note.
- This computer currently has no Python runtime. The optional Demucs + Basic
  Pitch integration is implemented and falls back safely, but its model path
  still needs runtime installation and real-song validation.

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
- Optional real-guitar reference audio for imported and extracted tabs
- Background rendering synchronized to the existing lead-in, start, stop,
  seeking, looping, and Practice Mode transport
- Scoring and reference-listening modes remain separate so speaker playback
  cannot satisfy microphone evaluation

### Tab Extractor

- Dedicated `Tab Extractor` top-menu window
- WAV, FLAC, MP3, M4A/AAC decoding and signal inspection
- High-resolution harmonic-salience analysis normalized to 44.1 kHz PCM
- Dual-resolution analysis: 2,048-sample transient windows own note attacks,
  while the longer spectral window owns low-note and chord pitch accuracy
- Confidence-rated attack alignment compensates for the centered pitch window
- Tempo-map estimation with half/double-tempo disambiguation and a straight
  rhythm preference when a triplet interpretation is equally plausible
- Adaptive straight, triplet, and swing quantization that preserves uncertain
  performed timing; explicit performed-timing and strict-sixteenth modes
- Strummed chord grouping across a 75 ms attack spread
- Optional local Demucs `htdemucs_6s` guitar isolation followed by Spotify
  Basic Pitch polyphonic note and pitch-bend transcription
- Safe native High Accuracy fallback when the optional Python models are absent
- Model-backed analysis retains the isolated Demucs guitar stem for timing and
  listen-back verification instead of comparing a guitar-only render directly
  with vocals, drums, bass, and other pitched instruments in the full mix
- Confidence-rated six-string string/fret assignment for notes and chords up to
  six simultaneous strings
- Whole-phrase dynamic-programming string/fret selection with chord
  playability, hand-position continuity, repeated-pitch string continuity, and
  same-string legato preferences
- Continuous pitch-contour and pick-transient tracking for conservative bend,
  hammer-on, pull-off, slide, and vibrato inference
- Timing confidence displayed independently from pitch confidence
- A mandatory listen-back pass compares the synthesized tab with the isolated
  guitar stem when available, or with the original source as a conservative
  fallback
- Every note is independently rated for pitch, timing, duration, technique,
  and playable string/fret assignment; the note's verified confidence is the
  lowest of those aspects
- Expected silence is measured in consecutive regions so a missed source note
  is treated as unexplained activity rather than silently exported as a rest
- Guitar Pro export and Tab Trainer handoff remain disabled unless every note,
  every silence region, and the whole-song score are each at least 95%
- Any manual edit invalidates verification and requires `Listen Back & Verify`
  again before export
- Exported notation and extracted Trainer songs start at the first verified
  guitar note, preventing an audio-file intro offset from becoming empty
  measures in Guitar Pro or TuxGuitar
- Local, user-triggered correction records with timing mean absolute error and
  pitch, fingering, technique, added-note, and removed-note measurements; source
  audio is never copied into the feedback store
- Editable note table for start, length, string, and fret corrections
- Real DI electric-guitar sample preview with pitch anchors, three round
  robins, stable medium-force articulation, a transparent anti-clipping mix
  bus, play, pause, stop, and seeking
- Guitar Pro 7+ `.gp` export through AlphaTab `Gp7Exporter`
- Direct handoff of the edited draft to the Tab Trainer highway
- Visible warning that mixed-song output is an editable draft, not guaranteed
  source separation or studio-quality transcription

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
4. With explicit approval for the large dependency download, install a
   supported 64-bit Python runtime plus `demucs` and `basic-pitch`, then validate
   the implemented model path against authorized full-song audio.
5. Build a small labeled regression corpus from direct guitar, PC-mic amp,
   isolated guitar, and full mixes. Save user corrections and track onset,
   pitch, chord-set, string/fret, and technique accuracy by signal path.
6. Calibrate the 95% verification scores against the labeled real-input corpus;
   the gate is deliberately strict and must not be weakened merely to increase
   the pass rate.
7. Add palm-mute inference after the correction corpus provides enough real
   examples to distinguish muting from naturally short notes.
8. Add OGG decoding when a compatible decoder dependency is available.
9. Build a dedicated chord-practice window separate from normal tab playback.
10. Add performance results and coaching feedback for missed, wrong, or muted
   notes.
11. Consider optional wrong-note string feedback only if explicitly requested.
12. Later tutor modes may include scale practice and ear training.

## Song analysis and reference playback direction

The first functional local-analysis slice is implemented. The following items
describe its ownership boundaries plus later accuracy and playback upgrades.

- Contain the complete user workflow in a dedicated `TabExtractorWindow`.
- Open the window from a top application-menu item labeled `Tab Extractor...`.
- Keep `TabExtractorWindow` responsible only for workflow presentation and user
  interaction; it must not own decoding, source separation, transcription,
  score construction, Guitar Pro export, or synthesized audio rendering.
- Accept WAV, FLAC, MP3, and M4A/AAC audio that the user is authorized to
  analyze. OGG remains a later decoder addition.
- Normalize supported formats to a shared PCM analysis format.
- High Accuracy first attempts the bundled local bridge to Demucs
  `htdemucs_6s` and Spotify Basic Pitch. If Python or either package is absent,
  it reports the fallback and runs the improved deterministic analyzer.
- Analysis separately owns attack timing, pitch tracking, tempo maps, adaptive
  rhythm, whole-phrase string/fret positions, bends, hammer-ons, pull-offs,
  slides, and vibrato with confidence ratings. Palm muting remains a later
  labeled-data milestone.
- Treat generated notation as an editable draft rather than guaranteed-perfect
  tablature.
- Build the result as an alphaTab score and export it with `Gp7Exporter`.
- Provide a synthesized guitar reference so the user can hear the expected tab.
- The extractor preview directly renders 204 CC0 Emilyguitar DI recordings.
  The focused asset set spans the six-string guitar range with four available
  dynamic layers and three round robins. Extracted notes use a stable
  medium-force layer because transcription confidence is not musical velocity.
  The renderer applies note releases, subtle chord-string staggering,
  attack-softened legato destinations, continuous bend pitch curves, and only
  transparent peak protection; it does not distort the combined chord bus or
  use a General MIDI/SoundFont guitar patch. Dedicated palm-mute, slide,
  vibrato, and release articulations remain later realism upgrades.
- Keep synthesized reference playback separate from microphone capture and
  performance evaluation.
- Main-trainer reference playback is prepared in the background and uses the
  existing `PlaybackSession` as its only clock. The `Guitar Audio` transport
  toggle switches from live scoring to reference listening while playback is
  active; Practice Mode turns the reference off before microphone evaluation.

### Tab Extractor window workflow

1. Select or drop an authorized audio file.
2. Display file metadata and validate the format.
3. Choose the guitar part or extraction options when needed.
4. Analyze with visible progress and cancellation.
5. Render the draft and listen back against the isolated guitar stem or source.
6. Require at least 95% for pitch, timing, duration, technique, fingering,
   every note, every silence region, and the whole song.
7. Review confidence, tuning, tempo, measures, and any withheld draft notes.
8. Correct uncertain notes, then run `Listen Back & Verify` again.
9. Preview the verified result with synthesized guitar playback.
10. Send only a verified draft to Tab Trainer or export it as Guitar Pro `.gp`.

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
