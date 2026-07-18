namespace tab_trainer.Models
{
    public enum StrumDirection
    {
        Down,
        Up
    }

    public class ChordShape
    {
        public string Name { get; set; } = "";

        // Low E -> High E
        // -1 = muted
        // 0 = open
        public int[] Frets { get; set; } = new int[6];

        // Finger numbers (0 = none)
        public int[] Fingers { get; set; } = new int[6];

        public StrumDirection Direction { get; set; }
    }
}