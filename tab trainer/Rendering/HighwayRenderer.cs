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
        public IEnumerable<NoteVisual> CreateMovingNoteVisuals(
    IEnumerable<SongNote> notes,
    double currentPlaybackTimeSeconds,
    double currentNoteStartTimeSeconds,
    double noteSpawnX)
        {
            SongNote? currentNote = null;

            foreach (SongNote note in notes)
            {
                currentNote ??= note;

                double noteOffsetSeconds =
                    note.StartTimeSeconds -
                    currentNote.StartTimeSeconds;

                double noteMovementStartTimeSeconds =
                    currentNoteStartTimeSeconds +
                    noteOffsetSeconds;

                yield return CreateMovingNoteVisual(
                    note,
                    currentPlaybackTimeSeconds,
                    noteMovementStartTimeSeconds,
                    noteSpawnX);
            }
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