using System.Collections.Generic;
using tab_trainer.Models;

namespace tab_trainer.Rendering
{
    public sealed class HighwayRenderer
    {
        private const double FirstStringCenter = 50;
        private const double StringSpacing = 60;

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
            foreach (SongNote note in notes)
            {
                double secondsUntilHit =
                    note.StartTimeSeconds -
                    currentPlaybackTimeSeconds;

                double x =
                    PlayLineX +
                    (secondsUntilHit * PixelsPerSecond);

                yield return CreateNoteVisual(
                    note,
                    x);
            }
        }

        private NoteVisual CreateNoteVisual(
            SongNote note,
            double x)
        {
            double y =
                FirstStringCenter +
                ((note.StringNumber - 1) * StringSpacing);

            NoteShape shape;
            double width;
            double height = 36;
            double cornerRadius;

            if (note.DurationSeconds >= 3.0)
            {
                shape = NoteShape.LongRectangle;
                width = 120;
                cornerRadius = 18;
            }
            else if (note.DurationSeconds >= 1.5)
            {
                shape = NoteShape.MediumRectangle;
                width = 80;
                cornerRadius = 18;
            }
            else if (note.DurationSeconds >= 0.75)
            {
                shape = NoteShape.RoundedSquare;
                width = 42;
                cornerRadius = 12;
            }
            else
            {
                shape = NoteShape.Circle;
                width = 36;
                cornerRadius = 18;
            }

            return new NoteVisual
            {
                X = x,
                Y = y,
                StringNumber = note.StringNumber,
                Fret = note.Fret,
                IsHit = x <= PlayLineX,

                Shape = shape,
                Width = width,
                Height = height,
                CornerRadius = cornerRadius
            };
        }
    }
}