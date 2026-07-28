using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using tab_trainer.Models;
using tab_trainer.Services;

namespace tab_trainer.ViewModels
{
    public sealed class TunerViewModel :
        INotifyPropertyChanged,
        IDisposable
    {
        private readonly INoteDetectionService _noteDetectionService;

        private string _noteName = "--";
        private string _frequencyText = "0.00 Hz";
        private string _centsText = "0.0 cents";
        private double _centsOffset;
        private double _confidence;
        private double _volume;
        private string _tuningStatus = "Play a note";
        private bool _isDisposed;

        public TunerViewModel(
            INoteDetectionService noteDetectionService)
        {
            _noteDetectionService =
                noteDetectionService ??
                throw new ArgumentNullException(
                    nameof(noteDetectionService));

            _noteDetectionService.DetectionAvailable +=
                NoteDetectionService_DetectionAvailable;
        }

        public event PropertyChangedEventHandler?
            PropertyChanged;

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

            NoteName =
                note.NoteName;

            FrequencyText =
                $"{note.Frequency:F2} Hz";

            CentsOffset =
                Math.Clamp(
                    note.CentsOff,
                    -50.0,
                    50.0);

            CentsText =
                $"{note.CentsOff:+0.0;-0.0;0.0} cents";

            Confidence =
                note.Confidence * 100.0;

            Volume =
                note.Volume;

            TuningStatus =
                GetTuningStatus(
                    note.CentsOff);
        }

        private static string GetTuningStatus(
            double centsOff)
        {
            double absoluteCents =
                Math.Abs(centsOff);

            if (absoluteCents <= 5.0)
            {
                return "In tune";
            }

            if (centsOff < 0)
            {
                return "Flat";
            }

            return "Sharp";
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

            _noteDetectionService.Stop();

            _isDisposed = true;
        }
    }
}