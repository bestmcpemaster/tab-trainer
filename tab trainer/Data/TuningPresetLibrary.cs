using System;
using System.Collections.Generic;
using tab_trainer.Models;
using tab_trainer.Services.Pitch;

namespace tab_trainer.Data
{
    /// <summary>
    /// Owns the built-in tunings for six-string guitar.
    /// Strings are stored in standard guitar-number order:
    /// string 1 is the high string and string 6 is the low string.
    /// </summary>
    public static class TuningPresetLibrary
    {
        public static TuningPreset Standard { get; } =
            CreatePreset(
                "Standard",
                64,
                59,
                55,
                50,
                45,
                40);

        public static TuningPreset DropD { get; } =
            CreatePreset(
                "Drop D",
                64,
                59,
                55,
                50,
                45,
                38);

        public static TuningPreset DStandard { get; } =
            CreatePreset(
                "D Standard",
                62,
                57,
                53,
                48,
                43,
                38);

        public static TuningPreset DropC { get; } =
            CreatePreset(
                "Drop C",
                62,
                57,
                53,
                48,
                43,
                36);

        public static TuningPreset OpenG { get; } =
            CreatePreset(
                "Open G",
                62,
                59,
                55,
                50,
                43,
                38);

        public static TuningPreset OpenD { get; } =
            CreatePreset(
                "Open D",
                62,
                57,
                54,
                50,
                45,
                38);

        public static TuningPreset HalfStepDown { get; } =
            CreatePreset(
                "Half Step Down",
                63,
                58,
                54,
                49,
                44,
                39);

        public static IReadOnlyList<TuningPreset> All { get; } =
            Array.AsReadOnly(
                new[]
                {
                    Standard,
                    DropD,
                    DStandard,
                    DropC,
                    OpenG,
                    OpenD,
                    HalfStepDown
                });

        private static TuningPreset CreatePreset(
            string name,
            int string1Midi,
            int string2Midi,
            int string3Midi,
            int string4Midi,
            int string5Midi,
            int string6Midi)
        {
            return new TuningPreset
            {
                Name = name,
                Strings =
                    Array.AsReadOnly(
                        new[]
                        {
                            CreateString(1, string1Midi),
                            CreateString(2, string2Midi),
                            CreateString(3, string3Midi),
                            CreateString(4, string4Midi),
                            CreateString(5, string5Midi),
                            CreateString(6, string6Midi)
                        })
            };
        }

        private static TuningString CreateString(
            int stringNumber,
            int midiNote)
        {
            MusicalNote note =
                PitchConverter.FromMidi(
                    midiNote);

            return new TuningString
            {
                StringNumber = stringNumber,
                MidiNote = midiNote,
                NoteName = note.DisplayName,
                Frequency = note.Frequency
            };
        }
    }
}
