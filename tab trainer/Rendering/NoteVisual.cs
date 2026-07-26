namespace tab_trainer.Rendering
{
    public enum NoteShape
    {
        Circle,
        RoundedSquare,
        MediumRectangle,
        LongRectangle
    }

    public sealed class NoteVisual
    {
        public double X { get; init; }

        public double Y { get; init; }

        public int StringNumber { get; init; }

        public int Fret { get; init; }

        public bool IsHit { get; init; }

        public double Opacity { get; init; } = 1.0;

        public NoteShape Shape { get; init; }

        public double Width { get; init; }

        public double Height { get; init; }

        public double CornerRadius { get; init; }
    }
}