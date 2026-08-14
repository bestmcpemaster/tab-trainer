using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;
using tab_trainer.Services.Pitch;

namespace tab_trainer.Services
{
    /// <summary>
    /// Stabilizes monophonic notes or polyphonic note sets before they are
    /// sent to scoring and UI components.
    /// </summary>
    public sealed class DetectionFilterService :
        INoteDetectionService,
        IDisposable
    {
        private readonly INoteDetectionService _source;
        private readonly Dictionary<int, NoteAccumulator>
            _candidateAccumulators = new();

        private readonly Dictionary<int, NoteAccumulator>
            _independentAccumulators = new();

        private readonly Dictionary<int, int>
            _independentFrameCounts = new();

        private int[] _candidateMidiSignature =
            Array.Empty<int>();

        private int _candidateFrameCount;
        private string? _lastEmittedSignature;
        private DateTime _lastEmissionTime;
        private bool _hasReportedDetection;
        private bool _isRunning;
        private bool _isDisposed;

        public DetectionFilterService(
            INoteDetectionService source)
        {
            _source =
                source ??
                throw new ArgumentNullException(
                    nameof(source));
        }

        public event EventHandler<DetectionFrame>?
            DetectionAvailable;

        public bool IsRunning =>
            _isRunning;

        public double MinimumConfidence { get; set; } =
            0.70;

        public double MinimumVolume { get; set; } =
            0.5;

        public int RequiredStableFrames { get; set; } =
            3;

        public double MaximumStableCentsRange { get; set; } =
            8.0;

        public bool StabilizeNotesIndependently { get; set; }

        public TimeSpan DuplicateSuppressionTime
        {
            get;
            set;
        } = TimeSpan.FromMilliseconds(100);

        public void Start()
        {
            ThrowIfDisposed();

            if (_isRunning)
            {
                return;
            }

            ResetState();

            _source.DetectionAvailable +=
                Source_DetectionAvailable;

            _source.Start();
            _isRunning = true;
        }

        public void Stop()
        {
            if (!_isRunning)
            {
                return;
            }

            _source.DetectionAvailable -=
                Source_DetectionAvailable;

            _source.Stop();
            ResetState();
            _isRunning = false;
        }

        public void ProcessSamples(
            ReadOnlySpan<float> samples)
        {
            ThrowIfDisposed();

            if (!_isRunning)
            {
                return;
            }

            _source.ProcessSamples(
                samples);
        }

        private void Source_DetectionAvailable(
            object? sender,
            DetectionFrame frame)
        {
            if (!_isRunning)
            {
                return;
            }

            IReadOnlyList<DetectedNote> usableNotes =
                frame.Notes
                    .Where(
                        PassesQualityChecks)
                    .GroupBy(
                        note => note.MidiNote)
                    .Select(
                        group => group
                            .OrderByDescending(
                                note =>
                                    note.Confidence)
                            .First())
                    .OrderBy(
                        note => note.MidiNote)
                    .ToArray();

            if (usableNotes.Count == 0)
            {
                ResetCandidate();
                ReportDetectionInterrupted(
                    frame.Timestamp);
                return;
            }

            if (StabilizeNotesIndependently)
            {
                ProcessIndependentCandidates(
                    usableNotes,
                    frame.Timestamp);

                return;
            }

            TrackCandidate(
                usableNotes);

            int requiredFrames =
                Math.Max(
                    1,
                    RequiredStableFrames);

            if (_candidateFrameCount <
                requiredFrames)
            {
                return;
            }

            DetectedNote[] stableNotes =
                _candidateMidiSignature
                    .Select(
                        midiNote =>
                            _candidateAccumulators[
                                midiNote]
                                .CreateDetectedNote())
                    .ToArray();

            ResetCandidate();

            EmitStableNotes(
                stableNotes,
                frame.Timestamp);
        }

        private void ProcessIndependentCandidates(
            IReadOnlyList<DetectedNote> detectedNotes,
            DateTime timestamp)
        {
            HashSet<int> detectedMidiNotes =
                detectedNotes
                    .Select(
                        note => note.MidiNote)
                    .ToHashSet();

            foreach (int missingMidiNote in
                     _independentAccumulators.Keys
                         .Where(
                             midiNote =>
                                 !detectedMidiNotes.Contains(
                                     midiNote))
                         .ToArray())
            {
                _independentAccumulators.Remove(
                    missingMidiNote);

                _independentFrameCounts.Remove(
                    missingMidiNote);
            }

            double maximumRange =
                Math.Max(
                    0.0,
                    MaximumStableCentsRange);

            foreach (DetectedNote detectedNote in
                     detectedNotes)
            {
                if (!_independentAccumulators.TryGetValue(
                        detectedNote.MidiNote,
                        out NoteAccumulator? accumulator))
                {
                    BeginIndependentCandidate(
                        detectedNote);
                    continue;
                }

                double minimumFrequency =
                    Math.Min(
                        accumulator.MinimumFrequency,
                        detectedNote.Frequency);

                double maximumFrequency =
                    Math.Max(
                        accumulator.MaximumFrequency,
                        detectedNote.Frequency);

                double centsRange =
                    PitchMath.FrequencyToCents(
                        maximumFrequency,
                        minimumFrequency);

                if (centsRange > maximumRange)
                {
                    BeginIndependentCandidate(
                        detectedNote);
                    continue;
                }

                accumulator.Add(
                    detectedNote);

                _independentFrameCounts[
                    detectedNote.MidiNote]++;
            }

            int requiredFrames =
                Math.Max(
                    1,
                    RequiredStableFrames);

            DetectedNote[] stableNotes =
                detectedNotes
                    .Where(
                        note =>
                            _independentFrameCounts[
                                note.MidiNote] >=
                            requiredFrames)
                    .Select(
                        note =>
                            _independentAccumulators[
                                note.MidiNote]
                                .CreateDetectedNote())
                    .OrderBy(
                        note => note.MidiNote)
                    .ToArray();

            if (stableNotes.Length == 0)
            {
                ReportDetectionInterrupted(
                    timestamp);
                return;
            }

            EmitStableNotes(
                stableNotes,
                timestamp);
        }

        private void BeginIndependentCandidate(
            DetectedNote detectedNote)
        {
            _independentAccumulators[
                detectedNote.MidiNote] =
                new NoteAccumulator(
                    detectedNote);

            _independentFrameCounts[
                detectedNote.MidiNote] = 1;
        }

        private void EmitStableNotes(
            IReadOnlyList<DetectedNote> stableNotes,
            DateTime timestamp)
        {
            int[] stableMidiNotes =
                stableNotes
                    .Select(
                        note => note.MidiNote)
                    .ToArray();

            string stableSignature =
                CreateSignature(
                    stableMidiNotes);

            DateTime now =
                DateTime.UtcNow;

            bool isDuplicate =
                string.Equals(
                    _lastEmittedSignature,
                    stableSignature,
                    StringComparison.Ordinal) &&
                now - _lastEmissionTime <
                DuplicateSuppressionTime;

            if (isDuplicate)
            {
                return;
            }

            _lastEmittedSignature =
                stableSignature;

            _lastEmissionTime = now;
            _hasReportedDetection = true;

            DetectionAvailable?.Invoke(
                this,
                new DetectionFrame
                {
                    Timestamp = timestamp,
                    Notes = stableNotes
                });
        }

        private void TrackCandidate(
            IReadOnlyList<DetectedNote> detectedNotes)
        {
            int[] signature =
                detectedNotes
                    .Select(
                        note => note.MidiNote)
                    .ToArray();

            if (!HasSameSignature(
                    signature))
            {
                BeginCandidate(
                    detectedNotes,
                    signature);
                return;
            }

            double maximumRange =
                Math.Max(
                    0.0,
                    MaximumStableCentsRange);

            foreach (DetectedNote detectedNote in
                     detectedNotes)
            {
                NoteAccumulator accumulator =
                    _candidateAccumulators[
                        detectedNote.MidiNote];

                double minimumFrequency =
                    Math.Min(
                        accumulator.MinimumFrequency,
                        detectedNote.Frequency);

                double maximumFrequency =
                    Math.Max(
                        accumulator.MaximumFrequency,
                        detectedNote.Frequency);

                double centsRange =
                    PitchMath.FrequencyToCents(
                        maximumFrequency,
                        minimumFrequency);

                if (centsRange > maximumRange)
                {
                    BeginCandidate(
                        detectedNotes,
                        signature);
                    return;
                }
            }

            foreach (DetectedNote detectedNote in
                     detectedNotes)
            {
                _candidateAccumulators[
                        detectedNote.MidiNote]
                    .Add(
                        detectedNote);
            }

            _candidateFrameCount++;
        }

        private void BeginCandidate(
            IReadOnlyList<DetectedNote> detectedNotes,
            int[] signature)
        {
            _candidateMidiSignature =
                signature;

            _candidateAccumulators.Clear();

            foreach (DetectedNote detectedNote in
                     detectedNotes)
            {
                _candidateAccumulators.Add(
                    detectedNote.MidiNote,
                    new NoteAccumulator(
                        detectedNote));
            }

            _candidateFrameCount = 1;
        }

        private bool HasSameSignature(
            IReadOnlyList<int> signature)
        {
            if (_candidateMidiSignature.Length !=
                signature.Count)
            {
                return false;
            }

            for (int index = 0;
                 index < signature.Count;
                 index++)
            {
                if (_candidateMidiSignature[index] !=
                    signature[index])
                {
                    return false;
                }
            }

            return true;
        }

        private bool PassesQualityChecks(
            DetectedNote detectedNote)
        {
            return detectedNote.Confidence >=
                       MinimumConfidence &&
                   detectedNote.Volume >=
                       MinimumVolume;
        }

        private void ReportDetectionInterrupted(
            DateTime timestamp)
        {
            if (!_hasReportedDetection)
            {
                return;
            }

            _hasReportedDetection = false;

            DetectionAvailable?.Invoke(
                this,
                new DetectionFrame
                {
                    Timestamp = timestamp
                });
        }

        private void ResetCandidate()
        {
            _candidateMidiSignature =
                Array.Empty<int>();

            _candidateAccumulators.Clear();
            _candidateFrameCount = 0;

            _independentAccumulators.Clear();
            _independentFrameCounts.Clear();
        }

        private void ResetState()
        {
            ResetCandidate();

            _lastEmittedSignature = null;
            _lastEmissionTime =
                DateTime.MinValue;
            _hasReportedDetection = false;
        }

        private static string CreateSignature(
            IReadOnlyList<int> midiNotes)
        {
            return string.Join(
                ",",
                midiNotes);
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(
                _isDisposed,
                this);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            Stop();

            if (_source is IDisposable disposableSource)
            {
                disposableSource.Dispose();
            }

            _isDisposed = true;
        }

        private sealed class NoteAccumulator
        {
            private readonly int _midiNote;
            private readonly string _noteName;
            private double _frequencySum;
            private double _confidenceSum;
            private double _volumeSum;
            private int _sampleCount;

            public NoteAccumulator(
                DetectedNote detectedNote)
            {
                _midiNote =
                    detectedNote.MidiNote;
                _noteName =
                    detectedNote.NoteName;

                MinimumFrequency =
                    detectedNote.Frequency;
                MaximumFrequency =
                    detectedNote.Frequency;

                Add(
                    detectedNote);
            }

            public double MinimumFrequency
            {
                get;
                private set;
            }

            public double MaximumFrequency
            {
                get;
                private set;
            }

            public void Add(
                DetectedNote detectedNote)
            {
                _frequencySum +=
                    detectedNote.Frequency;
                _confidenceSum +=
                    detectedNote.Confidence;
                _volumeSum +=
                    detectedNote.Volume;
                _sampleCount++;

                MinimumFrequency =
                    Math.Min(
                        MinimumFrequency,
                        detectedNote.Frequency);

                MaximumFrequency =
                    Math.Max(
                        MaximumFrequency,
                        detectedNote.Frequency);
            }

            public DetectedNote CreateDetectedNote()
            {
                int sampleCount =
                    Math.Max(
                        1,
                        _sampleCount);

                double averageFrequency =
                    _frequencySum /
                    sampleCount;

                double referenceFrequency =
                    PitchMath.MidiToFrequency(
                        _midiNote);

                return new DetectedNote
                {
                    Frequency = averageFrequency,
                    MidiNote = _midiNote,
                    NoteName = _noteName,
                    CentsOff =
                        PitchMath.FrequencyToCents(
                            averageFrequency,
                            referenceFrequency),
                    Confidence =
                        _confidenceSum /
                        sampleCount,
                    Volume =
                        _volumeSum /
                        sampleCount
                };
            }
        }
    }
}
