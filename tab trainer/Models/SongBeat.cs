using System.Collections.Generic;

namespace tab_trainer.Models
{
    /// <summary>
    /// Represents a beat and all notes that begin on that beat.
    /// </summary>
    public sealed class SongBeat
    {
        /// <summary>
        /// Beat start time measured from the beginning of the song.
        /// </summary>
        public double StartTimeSeconds { get; set; }

        public double DurationSeconds { get; set; }

        public List<SongNote> Notes { get; } = new();
    }
}
