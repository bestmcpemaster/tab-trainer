using System;
using System.Collections.Generic;

namespace tab_trainer.Models
{
    public sealed class DetectionFrame
    {
        public DateTime Timestamp { get; init; }
            = DateTime.UtcNow;

        public IReadOnlyList<DetectedNote> Notes
        { get; init; }
            = Array.Empty<DetectedNote>();

        public bool HasNotes =>
            Notes.Count > 0;
    }
}