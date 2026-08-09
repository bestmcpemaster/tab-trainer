using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using tab_trainer.Data;
using tab_trainer.Models;
using tab_trainer.Services;
using tab_trainer.Services.Pitch;

namespace tab_trainer.ViewModels
{
    public sealed class TunerViewModel :
        INotifyPropertyChanged,
        IDisposable
    {
        private const double InTuneToleranceCents = 5.0;
        private const double InTuneExitToleranceCents = 8.0;

        private readonly INoteDetectionService _noteDetectionService;
        private readonly AudioInputService _audioInputService;

        private string _noteName = "--";
        private string _frequencyText = "0.00 Hz";
        private string _centsText = "0.0 cents";
        private double _centsOffset;
        private double _confidence;
        private double _volume;
        private string _tuningStatus = "Play string 6";
        private string _targetNoteName = "--";
        private string _targetFrequencyText = "-- Hz";
        private bool _hasTuningFeedback;
        private bool _isInTune;
        private TuningPreset _selectedTuningPreset =
            TuningPresetLibrary.Standard;
        private int _selectedString = 6;
        private DetectedNote? _lastDetectedNote;
        private bool _isDisposed;

        public TunerViewModel(
            INoteDetectionService noteDetectionService,
            AudioInputService audioInputService)
        {
            _noteDetectionService =
                noteDetectionService ??
                throw new ArgumentNullException(
                    nameof(noteDetectionService));

            _audioInputService =
                audioInputService ??
                throw new ArgumentNullException(
                    nameof(audioInputService));

            _noteDetectionService.DetectionAvailable +=
                NoteDetectionService_DetectionAvailable;

            _audioInputService.InputLevelChanged +=
                AudioInputService_InputLevelChanged;

            UpdateTarget();
        }

        public event PropertyChangedEventHandler?
            PropertyChanged;

        public IReadOnlyList<TuningPreset> TuningPresets =>
            TuningPresetLibrary.All;

        public TuningPreset SelectedTuningPreset
        {
            get => _selectedTuningPreset;

            set
            {
                ArgumentNullException.ThrowIfNull(value);

                if (ReferenceEquals(
                        _selectedTuningPreset,
                        value))
                {
                    return;
                }

                _selectedTuningPreset = value;
                OnPropertyChanged();

                UpdateTarget();
            }
        }

        public int SelectedString
        {
            get => _selectedString;

            set
            {
                if (value < 1 || value > 6)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        "A guitar string number must be from 1 through 6.");
                }

                if (_selectedString == value)
                {
                    return;
                }

                _selectedString = value;
                OnPropertyChanged();

                UpdateTarget();
            }
        }

        public string TargetNoteName
        {
            get => _targetNoteName;

            private set
            {
                if (_targetNoteName == value)
                {
                    return;
                }

                _targetNoteName = value;
                OnPropertyChanged();
            }
        }

        public string TargetFrequencyText
        {
            get => _targetFrequencyText;

            private set
            {
                if (_targetFrequencyText == value)
                {
                    return;
                }

                _targetFrequencyText = value;
                OnPropertyChanged();
            }
        }

        public bool HasTuningFeedback
        {
            get => _hasTuningFeedback;

            private set
            {
                if (_hasTuningFeedback == value)
                {
                    return;
                }

                _hasTuningFeedback = value;
                OnPropertyChanged();
            }
        }

        public bool IsInTune
        {
            get => _isInTune;

            private set
            {
                if (_isInTune == value)
                {
                    return;
                }

                _isInTune = value;
                OnPropertyChanged();
            }
        }

        public string NoteName
        {
            get => _noteName;

            private set
            {
                if (_noteName == value)
                {
                    return;
                }

                _noteName = value;
                OnPropertyChanged();
            }
        }

        public string FrequencyText
        {
            get => _frequencyText;

            private set
            {
                if (_frequencyText == value)
                {
                    return;
                }

                _frequencyText = value;
                OnPropertyChanged();
            }
        }

        public string CentsText
        {
            get => _centsText;

            private set
            {
                if (_centsText == value)
                {
                    return;
                }

                _centsText = value;
                OnPropertyChanged();
            }
        }

        public double CentsOffset
        {
            get => _centsOffset;

            private set
            {
                if (Math.Abs(
                        _centsOffset - value) <
                    0.001)
                {
                    return;
                }

                _centsOffset = value;
                OnPropertyChanged();
            }
        }

        public double Confidence
        {
            get => _confidence;

            private set
            {
                if (Math.Abs(
                        _confidence - value) <
                    0.001)
                {
                    return;
                }

                _confidence = value;
                OnPropertyChanged();
            }
        }

        public double Volume
        {
            get => _volume;

            private set
            {
                if (Math.Abs(
                        _volume - value) <
                    0.001)
                {
                    return;
                }

                _volume = value;
                OnPropertyChanged();
            }
        }

        public string TuningStatus
        {
            get => _tuningStatus;

            private set
            {
                if (_tuningStatus == value)
                {
                    return;
                }

                _tuningStatus = value;
                OnPropertyChanged();
            }
        }

        public void Start()
        {
            ThrowIfDisposed();

            _noteDetectionService.Start();
        }

        public void Stop()
        {
            if (_isDisposed)
            {
                return;
            }

            _noteDetectionService.Stop();
        }

        private void NoteDetectionService_DetectionAvailable(
            object? sender,
            DetectionFrame frame)
        {
            if (!frame.HasNotes)
            {
                return;
            }

            DetectedNote note =
                frame.Notes[0];

            _lastDetectedNote = note;

            ApplyDetectedNote(note);
        }

        private void AudioInputService_InputLevelChanged(
            object? sender,
            double inputLevel)
        {
            Volume = inputLevel;
        }

        private void ApplyDetectedNote(
            DetectedNote note)
        {
            TuningString targetString =
                GetSelectedTuningString();

            double targetCentsOffset =
                PitchMath.FrequencyToCents(
                    note.Frequency,
                    targetString.Frequency);

            NoteName =
                note.NoteName;

            FrequencyText =
                $"{note.Frequency:F2} Hz";

            CentsOffset =
                Math.Clamp(
                    targetCentsOffset,
                    -50.0,
                    50.0);

            CentsText =
                $"{targetCentsOffset:+0.0;-0.0;0.0} cents";

            Confidence =
                note.Confidence * 100.0;

            HasTuningFeedback = true;

            double absoluteTargetCents =
                Math.Abs(
                    targetCentsOffset);

            IsInTune =
                IsInTune
                    ? absoluteTargetCents <=
                        InTuneExitToleranceCents
                    : absoluteTargetCents <=
                        InTuneToleranceCents;

            TuningStatus =
                GetTuningStatus(
                    targetCentsOffset,
                    IsInTune);
        }

        private void UpdateTarget()
        {
            TuningString targetString =
                GetSelectedTuningString();

            TargetNoteName =
                targetString.NoteName;

            TargetFrequencyText =
                $"{targetString.Frequency:F2} Hz";

            if (_lastDetectedNote is not null)
            {
                ApplyDetectedNote(
                    _lastDetectedNote);

                return;
            }

            HasTuningFeedback = false;
            IsInTune = false;
            CentsOffset = 0.0;
            CentsText = "-- cents";
            TuningStatus =
                $"Play string {SelectedString}";
        }

        private TuningString GetSelectedTuningString()
        {
            foreach (TuningString tuningString in
                     SelectedTuningPreset.Strings)
            {
                if (tuningString.StringNumber ==
                    SelectedString)
                {
                    return tuningString;
                }
            }

            throw new InvalidOperationException(
                $"Tuning preset '{SelectedTuningPreset.Name}' " +
                $"does not define guitar string {SelectedString}.");
        }

        private static string GetTuningStatus(
            double centsOff,
            bool isInTune)
        {
            if (isInTune)
            {
                return "In Tune";
            }

            if (centsOff < 0)
            {
                return "Tune Up";
            }

            return "Tune Down";
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(
                _isDisposed,
                this);
        }

        private void OnPropertyChanged(
            [CallerMemberName]
            string? propertyName = null)
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(
                    propertyName));
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _noteDetectionService.DetectionAvailable -=
                NoteDetectionService_DetectionAvailable;

            _audioInputService.InputLevelChanged -=
                AudioInputService_InputLevelChanged;

            _noteDetectionService.Stop();

            _isDisposed = true;
        }
    }
}
