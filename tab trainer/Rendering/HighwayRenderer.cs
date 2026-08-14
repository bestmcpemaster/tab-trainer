using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Rendering
{
    public sealed class HighwayRenderer
    {
        private const double FirstStringCenter = 50;
        private const double StringSpacing = 60;

        private const double NoteHeight = 42;

        /*
         * Even the shortest notes should be wider than they are tall.
         * This keeps two-digit fret numbers readable while moving.
         */
        private const double MinimumNoteWidth = 48;

        /*
         * Longer notes can grow a little more before being clamped.
         */
        private const double MaximumNoteWidth = 140;
        private const double MinimumGap = 6;

        public HighwayRenderer(
            double playLineX,
            double pixelsPerSecond)
        {
            PlayLineX = playLineX;
            PixelsPerSecond = pixelsPerSecond;
        }

        public double PlayLineX { get; }

        public double PixelsPerSecond { get; }

        public IEnumerable<NoteVisual> CreateMovingNoteVisuals(
            IEnumerable<SongNote> notes,
            double currentPlaybackTimeSeconds)
        {
            List<SongNote> visibleNotes =
                notes
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToList();

            for (int index = 0;
                 index < visibleNotes.Count;
                 index++)
            {
                SongNote note =
                    visibleNotes[index];

                double secondsUntilHit =
                    note.StartTimeSeconds -
                    currentPlaybackTimeSeconds;

                double x =
                    PlayLineX +
                    (secondsUntilHit * PixelsPerSecond);

                double preferredWidth =
                    GetPreferredWidth(note);

                double availableWidth =
                    GetAvailableWidth(
                        visibleNotes,
                        index);

                double width =
                    Math.Clamp(
                        Math.Min(
                            preferredWidth,
                            availableWidth),
                        MinimumNoteWidth,
                        MaximumNoteWidth);

                yield return CreateNoteVisual(
                    note,
                    x,
                    width);
            }
        }

        private double GetAvailableWidth(
            IReadOnlyList<SongNote> notes,
            int currentIndex)
        {
            SongNote currentNote =
                notes[currentIndex];

            double availableWidth =
                MaximumNoteWidth;

            for (int index = currentIndex - 1;
                 index >= 0;
                 index--)
            {
                SongNote previousNote =
                    notes[index];

                if (previousNote.StringNumber !=
                    currentNote.StringNumber)
                {
                    continue;
                }

                double distance =
                    (currentNote.StartTimeSeconds -
                     previousNote.StartTimeSeconds) *
                    PixelsPerSecond;

                availableWidth =
                    Math.Min(
                        availableWidth,
                        distance - MinimumGap);

                break;
            }

            for (int index = currentIndex + 1;
                 index < notes.Count;
                 index++)
            {
                SongNote nextNote =
                    notes[index];

                if (nextNote.StringNumber !=
                    currentNote.StringNumber)
                {
                    continue;
                }

                double distance =
                    (nextNote.StartTimeSeconds -
                     currentNote.StartTimeSeconds) *
                    PixelsPerSecond;

                availableWidth =
                    Math.Min(
                        availableWidth,
                        distance - MinimumGap);

                break;
            }

            return Math.Max(
                availableWidth,
                MinimumNoteWidth);
        }

        private double GetPreferredWidth(
            SongNote note)
        {
            double durationWidth =
                note.DurationSeconds *
                PixelsPerSecond;

            /*
             * Every note is a wide capsule, like the reference images.
             * Short notes still receive enough horizontal room for
             * two-digit fret numbers.
             */
            return Math.Clamp(
                durationWidth,
                48,
                MaximumNoteWidth);
        }

        private NoteVisual CreateNoteVisual(
            SongNote note,
            double x,
            double width)
        {
            double y =
                FirstStringCenter +
                ((note.StringNumber - 1) *
                 StringSpacing);

            return new NoteVisual
            {
                X = x,
                Y = y,
                Width = width,
                Height = NoteHeight,
                CornerRadius = 12,
                StringNumber = note.StringNumber,
                Fret = note.Fret,
                EvaluationState =
                    x <= PlayLineX
                        ? note.EvaluationState
                        : NoteEvaluationState.Upcoming
            };
        }
    }
}
