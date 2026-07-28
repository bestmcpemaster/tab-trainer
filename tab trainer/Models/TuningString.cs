namespace tab_trainer.Models
{
    public sealed class TuningString
    {
        public int StringNumber { get; init; }

        public int MidiNote { get; init; }

        public string NoteName { get; init; } =
            string.Empty;

        public double Frequency { get; init; }
    }
}