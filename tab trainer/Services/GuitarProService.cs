using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AlphaTab.Importer;
using AlphaTab.Model;
using tab_trainer.Models;

using AlphaBar = AlphaTab.Model.Bar;
using AlphaBeat = AlphaTab.Model.Beat;
using AlphaNote = AlphaTab.Model.Note;
using AlphaTrack = AlphaTab.Model.Track;

namespace tab_trainer.Services
{
    /// <summary>
    /// Loads Guitar Pro files through AlphaTab and converts them into
    /// Tab Trainer's internal song model.
    /// </summary>
    public sealed class GuitarProService
    {
        private const double MidiTicksPerQuarterNote = 960.0;

        private static readonly HashSet<string> SupportedExtensions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ".gp3",
                ".gp4",
                ".gp5",
                ".gpx",
                ".gp"
            };

        public bool CanLoad(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            string extension = Path.GetExtension(filePath);
            return SupportedExtensions.Contains(extension);
        }

        public Song Load(string filePath)
        {
            ValidateFile(filePath);

            byte[] fileData = File.ReadAllBytes(filePath);
            Score alphaTabScore = ScoreLoader.LoadScoreFromBytes(fileData);

            return ConvertScore(alphaTabScore, filePath);
        }

        private static void ValidateFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException(
                    "A Guitar Pro file path is required.",
                    nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    "The selected Guitar Pro file could not be found.",
                    filePath);
            }

            string extension = Path.GetExtension(filePath);

            if (!SupportedExtensions.Contains(extension))
            {
                throw new NotSupportedException(
                    $"The file type '{extension}' is not supported.");
            }
        }

        private static Song ConvertScore(
            Score alphaTabScore,
            string filePath)
        {
            int tempo = GetTempo(alphaTabScore);

            Song song = new()
            {
                Title = GetTextOrFallback(
                    alphaTabScore.Title,
                    Path.GetFileNameWithoutExtension(filePath)),

                Artist = GetTextOrFallback(
                    alphaTabScore.Artist,
                    "Unknown artist"),

                Album = alphaTabScore.Album ?? string.Empty,

                Tempo = tempo
            };

            ApplyInitialTimeSignature(song, alphaTabScore);

            foreach (AlphaTrack alphaTabTrack in alphaTabScore.Tracks)
            {
                SongTrack track = ConvertTrack(alphaTabTrack, tempo);
                song.Tracks.Add(track);
            }

            return song;
        }

        private static SongTrack ConvertTrack(
            AlphaTrack alphaTabTrack,
            int tempo)
        {
            SongTrack track = new()
            {
                Name = GetTextOrFallback(
                    alphaTabTrack.Name,
                    "Track"),

                Instrument = GetTextOrFallback(
                    alphaTabTrack.ShortName,
                    "Guitar")
            };

            /*
             * A track can contain multiple staves. For this first import
             * milestone, all bars from every staff are added to the same
             * internal SongTrack.
             */
            foreach (Staff alphaTabStaff in alphaTabTrack.Staves)
            {
                foreach (AlphaBar alphaTabBar in alphaTabStaff.Bars)
                {
                    SongMeasure measure =
                        ConvertMeasure(alphaTabBar, tempo);

                    track.Measures.Add(measure);
                }
            }

            return track;
        }

        private static SongMeasure ConvertMeasure(
            AlphaBar alphaTabBar,
            int tempo)
        {
            SongMeasure measure = new()
            {
                Number = (int)Math.Round(alphaTabBar.Index) + 1,
                TimeSignatureNumerator =
                    (int)Math.Round(
                        alphaTabBar.MasterBar.TimeSignatureNumerator),
                TimeSignatureDenominator =
                    (int)Math.Round(
                        alphaTabBar.MasterBar.TimeSignatureDenominator)
            };

            foreach (Voice alphaTabVoice in alphaTabBar.Voices)
            {
                foreach (AlphaBeat alphaTabBeat in alphaTabVoice.Beats)
                {
                    SongBeat beat = ConvertBeat(alphaTabBeat, tempo);

                    /*
                     * Rests have no notes. They are not useful to the note
                     * highway yet, so only playable beats are retained.
                     */
                    if (beat.Notes.Count > 0)
                    {
                        measure.Beats.Add(beat);
                    }
                }
            }

            /*
             * Multiple AlphaTab voices can produce beats out of chronological
             * order when they are appended. Sort them for the trainer.
             */
            List<SongBeat> orderedBeats = measure.Beats
                .OrderBy(beat => beat.StartTimeSeconds)
                .ToList();

            measure.Beats.Clear();
            measure.Beats.AddRange(orderedBeats);

            return measure;
        }

        private static SongBeat ConvertBeat(
            AlphaBeat alphaTabBeat,
            int tempo)
        {
            double startTimeSeconds =
                GetBeatStartTimeSeconds(alphaTabBeat, tempo);

            double durationSeconds =
                MidiTicksToSeconds(
                    alphaTabBeat.PlaybackDuration,
                    tempo);

            SongBeat beat = new()
            {
                StartTimeSeconds = startTimeSeconds,
                DurationSeconds = durationSeconds
            };

            foreach (AlphaNote alphaTabNote in alphaTabBeat.Notes)
            {
                SongNote note = ConvertNote(
                alphaTabNote,
                startTimeSeconds,
                durationSeconds);

                beat.Notes.Add(note);
            }

            return beat;
        }

        private static SongNote ConvertNote(
            AlphaNote alphaTabNote,
            double startTimeSeconds,
            double beatDurationSeconds)
        {
            bool hasSlide =
                alphaTabNote.SlideOrigin is not null ||
                alphaTabNote.SlideTarget is not null;

            double slideSemitones =
                alphaTabNote.SlideTarget is not null
                    ? alphaTabNote.SlideTarget.Fret - alphaTabNote.Fret
                    : 0.0;

            bool hasVibrato =
                !Equals(
                    alphaTabNote.Vibrato,
                    default(VibratoType));

            bool isHammerPullOrigin =
                alphaTabNote.IsHammerPullOrigin;

            double destinationFret =
                alphaTabNote.HammerPullDestination?.Fret ??
                alphaTabNote.Fret;

            bool isHammerOn =
                isHammerPullOrigin &&
                destinationFret > alphaTabNote.Fret;

            bool isPullOff =
                isHammerPullOrigin &&
                destinationFret < alphaTabNote.Fret;

            double bendSemitones =
                alphaTabNote.MaxBendPoint is BendPoint bendPoint
                    ? Math.Max(0.0, bendPoint.Value / 2.0)
                    : 0.0;

            return new SongNote
            {
                // AlphaTab numbers six-string guitar strings from the
                // lowest-pitched string upward. Tab Trainer uses the
                // conventional guitar numbering where string 1 is the
                // highest-pitched string, so reverse the imported value.
                StringNumber =
                    7 -
                    (int)Math.Round(alphaTabNote.String),

                Fret =
                    (int)Math.Round(alphaTabNote.Fret),

                MidiNote =
                    (int)Math.Round(alphaTabNote.RealValue),
                StartTimeSeconds = startTimeSeconds,

                DurationSeconds =
                    beatDurationSeconds *
                    Math.Max(alphaTabNote.DurationPercent, 0),

                IsTie =
                    alphaTabNote.IsTieDestination ||
                    alphaTabNote.IsTieOrigin,

                IsHammerOn =
                    isHammerOn,

                IsPullOff =
                    isPullOff,

                IsSlide =
                    hasSlide,

                SlideSemitones =
                    slideSemitones,

                IsBend =
                    alphaTabNote.HasBend,

                BendSemitones =
                    bendSemitones,

                IsPalmMuted =
                    alphaTabNote.IsPalmMute,

                IsHarmonic =
                    alphaTabNote.IsHarmonic,

                HasVibrato =
                    hasVibrato
            };
        }

        private static double GetBeatStartTimeSeconds(
            AlphaBeat beat,
            int tempo)
        {
            /*
             * AlphaTab supplies Timer in milliseconds when timing has been
             * calculated. This is preferred because it accounts for more of
             * the score's playback information.
             */
            if (beat.Timer.HasValue)
            {
                return beat.Timer.Value / 1000.0;
            }

            return MidiTicksToSeconds(
                beat.AbsolutePlaybackStart,
                tempo);
        }

        private static double MidiTicksToSeconds(
            double midiTicks,
            int tempo)
        {
            if (midiTicks <= 0)
            {
                return 0;
            }

            int safeTempo = tempo > 0 ? tempo : 120;
            double quarterNotes = midiTicks / MidiTicksPerQuarterNote;
            double secondsPerQuarterNote = 60.0 / safeTempo;

            return quarterNotes * secondsPerQuarterNote;
        }

        private static void ApplyInitialTimeSignature(
            Song song,
            Score score)
        {
            if (score.MasterBars.Count == 0)
            {
                return;
            }

            MasterBar firstMasterBar = score.MasterBars[0];

            song.TimeSignatureNumerator =
                (int)Math.Round(
                    firstMasterBar.TimeSignatureNumerator);

            song.TimeSignatureDenominator =
                (int)Math.Round(
                    firstMasterBar.TimeSignatureDenominator);
        }

        private static int GetTempo(Score score)
        {
            if (score.Tempo > 0)
            {
                return (int)Math.Round(score.Tempo);
            }

            return 120;
        }

        private static string GetTextOrFallback(
            string? value,
            string fallback)
        {
            return string.IsNullOrWhiteSpace(value)
                ? fallback
                : value;
        }
    }
}
