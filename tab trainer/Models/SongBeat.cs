using System.Collections.Generic;

namespace tab_trainer.Models
{
    public sealed class SongBeat
    {
        public double StartTimeSeconds { get; set; }

        public double DurationSeconds { get; set; }

        public List<SongNote> Notes { get; } = new();
    }
}