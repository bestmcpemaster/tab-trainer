using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Data
{
    public static class ChordLibrary
    {
        public static IReadOnlyList<ChordShape> All { get; } =
            new List<ChordShape>
            {
                new()
                {
                    Name = "G",
                    Frets = new[] { 3, 2, 0, 0, 0, 3 },
                    Fingers = new[] { 2, 1, 0, 0, 0, 3 },
                    Direction = StrumDirection.Down
                },

                new()
                {
                    Name = "C",
                    Frets = new[] { -1, 3, 2, 0, 1, 0 },
                    Fingers = new[] { 0, 3, 2, 0, 1, 0 },
                    Direction = StrumDirection.Down
                },

                new()
                {
                    Name = "D",
                    Frets = new[] { -1, -1, 0, 2, 3, 2 },
                    Fingers = new[] { 0, 0, 0, 1, 3, 2 },
                    Direction = StrumDirection.Down
                },

                new()
                {
                    Name = "A",
                    Frets = new[] { -1, 0, 2, 2, 2, 0 },
                    Fingers = new[] { 0, 0, 1, 2, 3, 0 },
                    Direction = StrumDirection.Down
                },

                new()
                {
                    Name = "E",
                    Frets = new[] { 0, 2, 2, 1, 0, 0 },
                    Fingers = new[] { 0, 2, 3, 1, 0, 0 },
                    Direction = StrumDirection.Down
                },

                new()
                {
                    Name = "Am",
                    Frets = new[] { -1, 0, 2, 2, 1, 0 },
                    Fingers = new[] { 0, 0, 2, 3, 1, 0 },
                    Direction = StrumDirection.Down
                },

                new()
                {
                    Name = "Em",
                    Frets = new[] { 0, 2, 2, 0, 0, 0 },
                    Fingers = new[] { 0, 2, 3, 0, 0, 0 },
                    Direction = StrumDirection.Down
                }
            };

        public static ChordShape GetByName(string name)
        {
            ChordShape? chord = All.FirstOrDefault(
                item => string.Equals(
                    item.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase));

            return chord
                ?? throw new ArgumentException(
                    $"Chord '{name}' was not found.",
                    nameof(name));
        }
    }
}
