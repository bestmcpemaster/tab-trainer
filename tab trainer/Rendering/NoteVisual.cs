namespace tab_trainer.Rendering
{
    public sealed class NoteVisual
    {
        public double X { get; init; }

        public double Y { get; init; }

        public double Width { get; init; }

        public double Height { get; init; }

        public double CornerRadius { get; init; }

        public int StringNumber { get; init; }

        public int Fret { get; init; }

        public Models.NoteEvaluationState EvaluationState
        {
            get;
            init;
        }

        public double Opacity { get; init; } = 1.0;
    }
}
