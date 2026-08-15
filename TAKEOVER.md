# Tab Trainer Takeover Guide

Updated: August 14, 2026

## Project identity

Tab Trainer is a professional training application dedicated to six-string
guitar. Standard guitar numbering is always used: string 1 is high E and
string 6 is low E.

Read `C:\Users\brand\OneDrive\Desktop\ARCHITECTURE.md` before changing the
project. Preserve ownership boundaries, prefer focused vertical changes, and
do not commit unless the user explicitly asks.

## Current repository state

- Branch: `0.5.2`
- Local `0.5.2` is four commits ahead of `origin/0.5.2`.
- The complete Tab Extractor vertical slice is implemented in the working tree
  but has not been committed.
- Last verified build: 0 errors and 0 warnings. The deterministic smoke suite,
  audio transcription, Guitar Pro round trip, synthesized WAV rendering, and
  hidden-window checks all pass.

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

### Tab Extractor

- Dedicated `Tab Extractor` top-menu window
- WAV, FLAC, MP3, M4A/AAC decoding and signal inspection
- High-resolution harmonic-salience analysis normalized to 44.1 kHz PCM
- Tempo estimation and sixteenth-note rhythm quantization
- Confidence-rated six-string string/fret assignment for notes and chords up to
  six simultaneous strings
- Continuous pitch-contour and pick-transient tracking for conservative bend,
  hammer-on, and pull-off inference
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
4. Integrate synthesized guitar playback for imported and generated tabs into
   the main trainer transport. Playback
   must use the existing transport, speed, seeking, looping, Practice Mode, and
   highway timing rather than creating a separate playback clock.
5. Improve mixed-song extraction with a true guitar-isolation model and add
   technique inference for slides, muting, and vibrato.
6. Add OGG decoding when a compatible decoder dependency is available.
7. Build a dedicated chord-practice window separate from normal tab playback.
8. Add performance results and coaching feedback for missed, wrong, or muted
   notes.
9. Consider optional wrong-note string feedback only if explicitly requested.
10. Later tutor modes may include scale practice and ear training.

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
- Current mixed-song analysis follows dominant pitched energy. Add true guitar
  isolation when a suitable local model is selected.
- Current analysis infers tempo, pitches, quantized rhythm, standard-tuning
  string/fret positions, bends, hammer-ons, and pull-offs with confidence
  ratings. Slides, muting, vibrato, and a true guitar-isolation model remain
  later accuracy milestones.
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
