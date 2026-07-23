using System;
using System.Windows;
using System.Windows.Controls;
using tab_trainer.Controls;
using tab_trainer.Data;
using tab_trainer.Models;

namespace tab_trainer.Presentation
{
    public sealed class ChordPresenter
    {
        private readonly MenuItem _chordsMenu;
        private readonly ChordDiagramControl _chordDiagram;
        private readonly TextBlock _currentChordNameText;
        private readonly TextBlock _strumDirectionText;
        private readonly TextBlock _strumDirectionLabel;

        public event EventHandler<ChordShape>? ChordSelected;

        public ChordPresenter(
            MenuItem chordsMenu,
            ChordDiagramControl chordDiagram,
            TextBlock currentChordNameText,
            TextBlock strumDirectionText,
            TextBlock strumDirectionLabel)
        {
            _chordsMenu = chordsMenu;
            _chordDiagram = chordDiagram;
            _currentChordNameText = currentChordNameText;
            _strumDirectionText = strumDirectionText;
            _strumDirectionLabel = strumDirectionLabel;
        }

        public void Initialize(string defaultChordName)
        {
            BuildMenu();

            ChordShape defaultChord =
                ChordLibrary.GetByName(defaultChordName);

            SelectChord(
                defaultChord,
                raiseSelectedEvent: false);
        }

        private void BuildMenu()
        {
            _chordsMenu.Items.Clear();

            foreach (ChordShape chord in ChordLibrary.All)
            {
                MenuItem chordMenuItem = new()
                {
                    Header = chord.Name,
                    Tag = chord,
                    IsCheckable = true
                };

                chordMenuItem.Click +=
                    ChordMenuItem_Click;

                _chordsMenu.Items.Add(
                    chordMenuItem);
            }
        }

        private void ChordMenuItem_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem &&
                menuItem.Tag is ChordShape chord)
            {
                SelectChord(
                    chord,
                    raiseSelectedEvent: true);
            }
        }

        private void SelectChord(
            ChordShape chord,
            bool raiseSelectedEvent)
        {
            _chordDiagram.Chord = chord;
            _currentChordNameText.Text = chord.Name;

            if (chord.Direction == StrumDirection.Up)
            {
                _strumDirectionText.Text = "↑";
                _strumDirectionLabel.Text = "Up strum";
            }
            else
            {
                _strumDirectionText.Text = "↓";
                _strumDirectionLabel.Text = "Down strum";
            }

            foreach (object item in _chordsMenu.Items)
            {
                if (item is MenuItem menuItem)
                {
                    menuItem.IsChecked =
                        menuItem.Tag is ChordShape menuChord &&
                        ReferenceEquals(
                            menuChord,
                            chord);
                }
            }

            if (raiseSelectedEvent)
            {
                ChordSelected?.Invoke(
                    this,
                    chord);
            }
        }
    }
}