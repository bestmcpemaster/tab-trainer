using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace tab_trainer.Models
{
    /// <summary>
    /// One editable note produced by audio transcription. Confidence remains
    /// attached to the draft instead of the final Song model because imported
    /// Guitar Pro scores are authoritative while extracted notes are estimates.
    /// </summary>
    public sealed class GuitarTabNoteDraft : INotifyPropertyChanged
    {
        private static readonly int[] StandardTuning =
        {
            64,
            59,
            55,
            50,
            45,
            40
        };

        private static readonly string[] NoteNames =
        {
            "C",
            "C#",
            "D",
            "D#",
            "E",
            "F",
            "F#",
            "G",
            "G#",
            "A",
            "A#",
            "B"
        };

        private double _startTimeSeconds;
        private double _durationSeconds;
        private int _stringNumber = 1;
        private int _fret;
        private double _confidence;
        private bool _isHammerOn;
        private bool _isPullOff;
        private bool _isLegatoDestination;
        private bool _isBend;
        private double _bendSemitones;

        public event PropertyChangedEventHandler? PropertyChanged;

        public double StartTimeSeconds
        {
            get => _startTimeSeconds;
            set
            {
                _startTimeSeconds = Math.Max(0.0, value);
                OnPropertyChanged();
            }
        }

        public double DurationSeconds
        {
            get => _durationSeconds;
            set
            {
                _durationSeconds = Math.Max(0.01, value);
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Conventional guitar string number: string 1 is the high E string.
        /// </summary>
        public int StringNumber
        {
            get => _stringNumber;
            set
            {
                _stringNumber = Math.Clamp(value, 1, 6);
                OnPropertyChanged();
                OnPropertyChanged(nameof(MidiNote));
                OnPropertyChanged(nameof(NoteName));
            }
        }

        public int Fret
        {
            get => _fret;
            set
            {
                _fret = Math.Clamp(value, 0, 24);
                OnPropertyChanged();
                OnPropertyChanged(nameof(MidiNote));
                OnPropertyChanged(nameof(NoteName));
            }
        }

        public int MidiNote =>
            StandardTuning[StringNumber - 1] + Fret;

        public string NoteName
        {
            get
            {
                int midiNote = MidiNote;
                int pitchClass = ((midiNote % 12) + 12) % 12;
                int octave = midiNote / 12 - 1;

                return $"{NoteNames[pitchClass]}{octave}";
            }
        }

        public double Confidence
        {
            get => _confidence;
            set
            {
                _confidence = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(ConfidencePercent));
            }
        }

        public double ConfidencePercent =>
            Confidence * 100.0;

        public bool IsHammerOn
        {
            get => _isHammerOn;
            set
            {
                _isHammerOn = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public bool IsPullOff
        {
            get => _isPullOff;
            set
            {
                _isPullOff = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public bool IsLegatoDestination
        {
            get => _isLegatoDestination;
            set
            {
                _isLegatoDestination = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public bool IsBend
        {
            get => _isBend;
            set
            {
                _isBend = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public double BendSemitones
        {
            get => _bendSemitones;
            set
            {
                _bendSemitones = Math.Clamp(value, 0.0, 4.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public string TechniqueLabel
        {
            get
            {
                if (IsBend)
                {
                    return $"Bend +{BendSemitones:0.#}";
                }

                if (IsHammerOn)
                {
                    return "Hammer-on";
                }

                if (IsPullOff)
                {
                    return "Pull-off";
                }

                return IsLegatoDestination
                    ? "Legato"
                    : string.Empty;
            }
        }

        internal bool StartsWithStrongAttack { get; set; }

        internal double OnsetStrength { get; set; }

        internal double PickAttackStrength { get; set; }

        internal double MaximumPitchOffsetCents { get; set; }

        internal double MinimumPitchOffsetCents { get; set; }

        private void OnPropertyChanged(
            [CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(propertyName));
        }
    }
}
