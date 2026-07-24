using tab_trainer.Models;

namespace tab_trainer.Rendering
{
    public sealed class HighwayRenderer
    {
        private const double FirstStringTop = 27;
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

        public NoteVisual CreateMovingNoteVisual(
            SongNote note,
            double currentTimeSeconds,
            double noteStartTimeSeconds,
            double noteSpawnX)
        {
            double elapsedSeconds =
                currentTimeSeconds -
                noteStartTimeSeconds;

            double x =
                noteSpawnX -
                (elapsedSeconds *
                 PixelsPerSecond);

            if (x <= PlayLineX)
            {
                x = PlayLineX;
            }

            return CreateNoteVisual(
                note,
                x);
        }

        private NoteVisual CreateNoteVisual(
            SongNote note,
            double x)
        {
            double y =
                FirstStringTop +
                ((note.StringNumber - 1) *
                 StringSpacing);

            return new NoteVisual
            {
                X = x,
                Y = y,
                StringNumber = note.StringNumber,
                Fret = note.Fret,
                IsHit = x <= PlayLineX
            };
        }
    }
}