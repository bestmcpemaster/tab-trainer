using System.Collections.Generic;

namespace tab_trainer.Rendering
{
    /// <summary>
    /// Represents everything that should currently be visible
    /// on the note highway.
    /// </summary>
    public sealed class RenderedHighway
    {
        public RenderedHighway(
            IReadOnlyList<NoteVisual> notes)
        {
            Notes = notes;
        }

        public IReadOnlyList<NoteVisual> Notes { get; }
    }
}