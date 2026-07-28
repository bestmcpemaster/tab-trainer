using System;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Filters noisy or unstable note detections before they
    /// are sent to scoring and UI components.
    /// </summary>
    public sealed class DetectionFilterService :
        INoteDetectionService,
        IDisposable
    {
        private readonly INoteDetectionService _source;

        private int? _candidateMidiNote;
        private int _candidateFrameCount;

        private int? _lastEmittedMidiNote;
        private DateTime _lastEmissionTime;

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

        /// <summary>
        /// Minimum confidence required for a detection.
        /// </summary>
        public double MinimumConfidence { get; set; } =
            0.70;

        /// <summary>
        /// Minimum relative input volume required.
        /// </summary>
        public double MinimumVolume { get; set; } =
            0.5;

        /// <summary>
        /// Number of consecutive frames required before
        /// accepting a newly detected note.
        /// </summary>
        public int RequiredStableFrames { get; set; } =
            2;

        /// <summary>
        /// Minimum time before emitting the same note again.
        /// </summary>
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

            _source.ProcessSamples(samples);
        }

        private void Source_DetectionAvailable(
            object? sender,
            DetectionFrame frame)
        {
            if (!_isRunning ||
                !frame.HasNotes)
            {
                ResetCandidate();
                return;
            }

            DetectedNote detectedNote =
                frame.Notes[0];

            if (!PassesQualityChecks(
                    detectedNote))
            {
                ResetCandidate();
                return;
            }

            TrackCandidate(
                detectedNote.MidiNote);

            int requiredFrames =
                Math.Max(
                    1,
                    RequiredStableFrames);

            if (_candidateFrameCount <
                requiredFrames)
            {
                return;
            }

            DateTime now =
                DateTime.UtcNow;

            bool isDuplicate =
                _lastEmittedMidiNote ==
                    detectedNote.MidiNote &&
                now - _lastEmissionTime <
                    DuplicateSuppressionTime;

            if (isDuplicate)
            {
                return;
            }

            _lastEmittedMidiNote =
                detectedNote.MidiNote;

            _lastEmissionTime =
                now;

            DetectionFrame filteredFrame =
                new()
                {
                    Timestamp =
                        frame.Timestamp,

                    Notes =
                        new[]
                        {
                            detectedNote
                        }
                };

            DetectionAvailable?.Invoke(
                this,
                filteredFrame);
        }

        private bool PassesQualityChecks(
            DetectedNote detectedNote)
        {
            if (detectedNote.Confidence <
                MinimumConfidence)
            {
                return false;
            }

            if (detectedNote.Volume <
                MinimumVolume)
            {
                return false;
            }

            return true;
        }

        private void TrackCandidate(
            int midiNote)
        {
            if (_candidateMidiNote ==
                midiNote)
            {
                _candidateFrameCount++;
                return;
            }

            _candidateMidiNote =
                midiNote;

            _candidateFrameCount =
                1;
        }

        private void ResetCandidate()
        {
            _candidateMidiNote =
                null;

            _candidateFrameCount =
                0;
        }

        private void ResetState()
        {
            ResetCandidate();

            _lastEmittedMidiNote =
                null;

            _lastEmissionTime =
                DateTime.MinValue;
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

            _isDisposed =
                true;
        }
    }
}