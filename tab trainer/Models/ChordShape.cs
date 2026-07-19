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

        // String order: Low E, A, D, G, B, High E
        // -1 = muted
        //  0 = open
        //  1+ = fret number
        public int[] Frets { get; set; } = new int[6];

        // Finger numbers:
        // 0 = no finger
        // 1 = index
        // 2 = middle
        // 3 = ring
        // 4 = little finger
        public int[] Fingers { get; set; } = new int[6];

        public StrumDirection Direction { get; set; } =
            StrumDirection.Down;
    }
}
