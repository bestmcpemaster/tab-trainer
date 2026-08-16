using System;
using System.Collections.Generic;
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

        private static readonly string[] AvailableTechniqueChoices =
        {
            "Plain",
            "Hammer-on",
            "Pull-off",
            "Legato destination",
            "Bend",
            "Slide up",
            "Slide down",
            "Vibrato"
        };

        private double _startTimeSeconds;
        private double _durationSeconds;
        private int _stringNumber = 1;
        private int _fret;
        private double _confidence;
        private double _timingConfidence;
        private double _durationConfidence;
        private double _techniqueConfidence;
        private double _fingeringConfidence;
        private double _verificationConfidence;
        private bool _isHammerOn;
        private bool _isPullOff;
        private bool _isLegatoDestination;
        private bool _isBend;
        private double _bendSemitones;
        private bool _isSlide;
        private double _slideSemitones;
        private bool _hasVibrato;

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
                OnPropertyChanged(nameof(VerificationBreakdown));
            }
        }

        public double ConfidencePercent =>
            Confidence * 100.0;

        public double TimingConfidence
        {
            get => _timingConfidence;
            set
            {
                _timingConfidence = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(TimingConfidencePercent));
                OnPropertyChanged(nameof(VerificationBreakdown));
            }
        }

        public double TimingConfidencePercent =>
            TimingConfidence * 100.0;

        public double DurationConfidence
        {
            get => _durationConfidence;
            set
            {
                _durationConfidence = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(VerificationBreakdown));
            }
        }

        public double TechniqueConfidence
        {
            get => _techniqueConfidence;
            set
            {
                _techniqueConfidence = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(VerificationBreakdown));
            }
        }

        public double FingeringConfidence
        {
            get => _fingeringConfidence;
            set
            {
                _fingeringConfidence = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(VerificationBreakdown));
            }
        }

        public double VerificationConfidence
        {
            get => _verificationConfidence;
            set
            {
                _verificationConfidence = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(VerificationConfidencePercent));
            }
        }

        public double VerificationConfidencePercent =>
            VerificationConfidence * 100.0;

        public double InterpretationConfidence =>
            Math.Min(TechniqueConfidence, FingeringConfidence);

        public string VerificationBreakdown =>
            $"Pitch {Confidence * 100.0:0.0}% • " +
            $"Timing {TimingConfidence * 100.0:0.0}% • " +
            $"Duration {DurationConfidence * 100.0:0.0}% • " +
            $"Technique interpretation {TechniqueConfidence * 100.0:0.0}% • " +
            $"Fingering plausibility {FingeringConfidence * 100.0:0.0}%";

        public double PerformedStartTimeSeconds { get; internal set; }

        public double TimingAdjustmentMilliseconds =>
            (StartTimeSeconds - PerformedStartTimeSeconds) * 1000.0;

        public bool WasQuantized { get; internal set; }

        public string RhythmGrid { get; internal set; } = string.Empty;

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

        public bool IsSlide
        {
            get => _isSlide;
            set
            {
                _isSlide = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public double SlideSemitones
        {
            get => _slideSemitones;
            set
            {
                _slideSemitones = Math.Clamp(value, -12.0, 12.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        public bool HasVibrato
        {
            get => _hasVibrato;
            set
            {
                _hasVibrato = value;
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

                if (IsSlide)
                {
                    return SlideSemitones >= 0.0
                        ? "Slide up"
                        : "Slide down";
                }

                if (HasVibrato)
                {
                    return "Vibrato";
                }

                return IsLegatoDestination
                    ? "Legato"
                    : string.Empty;
            }
        }

        public IReadOnlyList<string> TechniqueOptions =>
            AvailableTechniqueChoices;

        public string TechniqueChoice
        {
            get
            {
                if (IsBend)
                {
                    return "Bend";
                }

                if (IsHammerOn)
                {
                    return "Hammer-on";
                }

                if (IsPullOff)
                {
                    return "Pull-off";
                }

                if (IsSlide)
                {
                    return SlideSemitones < 0.0
                        ? "Slide down"
                        : "Slide up";
                }

                if (HasVibrato)
                {
                    return "Vibrato";
                }

                return IsLegatoDestination
                    ? "Legato destination"
                    : "Plain";
            }
            set
            {
                IsHammerOn = false;
                IsPullOff = false;
                IsLegatoDestination = false;
                IsBend = false;
                IsSlide = false;
                HasVibrato = false;

                switch (value)
                {
                    case "Hammer-on":
                        IsHammerOn = true;
                        break;
                    case "Pull-off":
                        IsPullOff = true;
                        break;
                    case "Legato destination":
                        IsLegatoDestination = true;
                        break;
                    case "Bend":
                        IsBend = true;
                        BendSemitones = BendSemitones > 0.0
                            ? BendSemitones
                            : 1.0;
                        break;
                    case "Slide up":
                        IsSlide = true;
                        SlideSemitones = SlideSemitones > 0.0
                            ? SlideSemitones
                            : 2.0;
                        break;
                    case "Slide down":
                        IsSlide = true;
                        SlideSemitones = SlideSemitones < 0.0
                            ? SlideSemitones
                            : -2.0;
                        break;
                    case "Vibrato":
                        HasVibrato = true;
                        break;
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(TechniqueLabel));
            }
        }

        internal bool StartsWithStrongAttack { get; set; }

        internal double DetectionConfidence { get; set; }

        internal double DetectionTimingConfidence { get; set; }

        internal double AcousticPitchConfidence { get; set; }

        internal double AcousticTimingConfidence { get; set; }

        internal double AcousticDurationConfidence { get; set; }

        internal double LocalStemEvidence { get; set; }

        internal double OnsetStrength { get; set; }

        internal double PickAttackStrength { get; set; }

        internal double MaximumPitchOffsetCents { get; set; }

        internal double MinimumPitchOffsetCents { get; set; }

        internal double ModelDurationEvidence { get; set; }

        internal double ModelPassSupport { get; set; }

        internal double ModelSourceAgreement { get; set; }

        internal double GuitarModelEvidence { get; set; }

        internal int? SuggestedStringNumber { get; set; }

        internal int? SuggestedFret { get; set; }

        internal int? ListenBackSuggestedMidiNote { get; set; }

        internal double ListenBackPitchCorrectionConfidence { get; set; }

        internal bool ListenBackShouldRemoveAsSilence { get; set; }

        private void OnPropertyChanged(
            [CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(propertyName));
        }
    }
}
