namespace tab_trainer.Rendering
{
    public sealed class NoteVisual
    {
        public double X { get; init; }

        public double Y { get; init; }

        public int StringNumber { get; init; }

        public int Fret { get; init; }

        public bool IsHit { get; init; }

        public double Opacity { get; init; } = 1.0;
    }
}