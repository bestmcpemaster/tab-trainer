using System;
using System.Collections.Generic;

namespace tab_trainer.Models
{
    public sealed class TuningPreset
    {
        public string Name { get; init; } =
            string.Empty;

        public IReadOnlyList<TuningString> Strings
        {
            get;
            init;
        } = Array.Empty<TuningString>();

        public override string ToString()
        {
            return Name;
        }
    }
}