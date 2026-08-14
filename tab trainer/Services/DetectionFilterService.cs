using System;
using tab_trainer.Models;
using tab_trainer.Services.Pitch;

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
        private double _candidateFrequencySum;
        private double _candidateConfidenceSum;
        private double _candidateVolumeSum;
        private double _candidateMinimumFrequency;
        private double _candidateMaximumFrequency;

        private int? _lastEmittedMidiNote;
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
            3;

        /// <summary>
        /// Maximum frequency spread allowed across a stable frame window.
        /// </summary>
        public double MaximumStableCentsRange { get; set; } =
            8.0;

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
                ReportDetectionInterrupted(
                    frame.Timestamp);
                return;
            }

            DetectedNote detectedNote =
                frame.Notes[0];

            if (!PassesQualityChecks(
                    detectedNote))
            {
                ResetCandidate();
                ReportDetectionInterrupted(
                    frame.Timestamp);
                return;
            }

            TrackCandidate(
                detectedNote);

            int requiredFrames =
                Math.Max(
                    1,
                    RequiredStableFrames);

            if (_candidateFrameCount <
                requiredFrames)
            {
                return;
            }

            DetectedNote stableDetectedNote =
                CreateStableDetectedNote(
                    detectedNote);

            ResetCandidate();

            DateTime now =
                DateTime.UtcNow;

            bool isDuplicate =
                _lastEmittedMidiNote ==
                    stableDetectedNote.MidiNote &&
                now - _lastEmissionTime <
                    DuplicateSuppressionTime;

            if (isDuplicate)
            {
                return;
            }

            _lastEmittedMidiNote =
                stableDetectedNote.MidiNote;

            _lastEmissionTime =
                now;

            _hasReportedDetection = true;

            DetectionFrame filteredFrame =
                new()
                {
                    Timestamp =
                        frame.Timestamp,

                    Notes =
                        new[]
                        {
                            stableDetectedNote
                        }
                };

            DetectionAvailable?.Invoke(
                this,
                filteredFrame);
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
            DetectedNote detectedNote)
        {
            if (_candidateMidiNote !=
                detectedNote.MidiNote)
            {
                BeginCandidate(
                    detectedNote);

                return;
            }

            double minimumFrequency =
                Math.Min(
                    _candidateMinimumFrequency,
                    detectedNote.Frequency);

            double maximumFrequency =
                Math.Max(
                    _candidateMaximumFrequency,
                    detectedNote.Frequency);

            double centsRange =
                PitchMath.FrequencyToCents(
                    maximumFrequency,
                    minimumFrequency);

            double maximumRange =
                Math.Max(
                    0.0,
                    MaximumStableCentsRange);

            if (centsRange > maximumRange)
            {
                BeginCandidate(
                    detectedNote);

                return;
            }

            _candidateFrameCount++;
            _candidateFrequencySum +=
                detectedNote.Frequency;
            _candidateConfidenceSum +=
                detectedNote.Confidence;
            _candidateVolumeSum +=
                detectedNote.Volume;
            _candidateMinimumFrequency =
                minimumFrequency;
            _candidateMaximumFrequency =
                maximumFrequency;
        }

        private void BeginCandidate(
            DetectedNote detectedNote)
        {
            _candidateMidiNote =
                detectedNote.MidiNote;

            _candidateFrameCount = 1;
            _candidateFrequencySum =
                detectedNote.Frequency;
            _candidateConfidenceSum =
                detectedNote.Confidence;
            _candidateVolumeSum =
                detectedNote.Volume;
            _candidateMinimumFrequency =
                detectedNote.Frequency;
            _candidateMaximumFrequency =
                detectedNote.Frequency;
        }

        private DetectedNote CreateStableDetectedNote(
            DetectedNote latestDetectedNote)
        {
            int frameCount =
                Math.Max(
                    1,
                    _candidateFrameCount);

            double averageFrequency =
                _candidateFrequencySum /
                frameCount;

            double referenceFrequency =
                PitchMath.MidiToFrequency(
                    latestDetectedNote.MidiNote);

            return new DetectedNote
            {
                Frequency = averageFrequency,
                MidiNote =
                    latestDetectedNote.MidiNote,
                NoteName =
                    latestDetectedNote.NoteName,
                CentsOff =
                    PitchMath.FrequencyToCents(
                        averageFrequency,
                        referenceFrequency),
                Confidence =
                    _candidateConfidenceSum /
                    frameCount,
                Volume =
                    _candidateVolumeSum /
                    frameCount
            };
        }

        private void ResetCandidate()
        {
            _candidateMidiNote =
                null;

            _candidateFrameCount =
                0;

            _candidateFrequencySum = 0.0;
            _candidateConfidenceSum = 0.0;
            _candidateVolumeSum = 0.0;
            _candidateMinimumFrequency = 0.0;
            _candidateMaximumFrequency = 0.0;
        }

        private void ResetState()
        {
            ResetCandidate();

            _lastEmittedMidiNote =
                null;

            _lastEmissionTime =
                DateTime.MinValue;

            _hasReportedDetection = false;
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
