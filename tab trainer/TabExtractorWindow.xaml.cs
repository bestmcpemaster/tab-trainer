using Microsoft.Win32;
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using tab_trainer.Models;
using tab_trainer.Services;

namespace tab_trainer
{
    /// <summary>
    /// Presents audio preparation, transcription review, synthesized preview,
    /// Guitar Pro export, and handoff to the main trainer window.
    /// </summary>
    public partial class TabExtractorWindow : Window
    {
        private readonly AudioFileInspectionService
            _audioFileInspectionService = new();

        private readonly GuitarTranscriptionService
            _guitarTranscriptionService = new();

        private readonly GuitarTabScoreService
            _guitarTabScoreService = new();

        private readonly GuitarTabPlaybackService
            _guitarTabPlaybackService = new();

        private readonly DispatcherTimer _playbackTimer;

        private CancellationTokenSource? _operationCancellation;
        private GuitarTabDraft? _draft;
        private string? _selectedAudioFilePath;
        private byte[]? _previewWaveData;
        private bool _isPreviewLoaded;
        private bool _isUpdatingPlaybackPosition;
        private bool _isClosing;

        public TabExtractorWindow()
        {
            InitializeComponent();

            _playbackTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };

            _playbackTimer.Tick += PlaybackTimer_Tick;
            _playbackTimer.Start();

            _guitarTabPlaybackService.PlaybackStopped +=
                GuitarTabPlaybackService_PlaybackStopped;
        }

        public Song? ExtractedSong { get; private set; }

        private void BrowseAudioButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = "Select Audio for Tab Extraction",
                Filter = _audioFileInspectionService.FileDialogFilter,
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
            {
                _ = LoadAudioFileAsync(dialog.FileName);
            }
        }

        private void TabExtractorWindow_PreviewDragOver(
            object sender,
            DragEventArgs e)
        {
            e.Effects = TryGetDroppedAudioFile(e.Data, out _)
                ? DragDropEffects.Copy
                : DragDropEffects.None;

            e.Handled = true;
        }

        private void TabExtractorWindow_Drop(
            object sender,
            DragEventArgs e)
        {
            if (!TryGetDroppedAudioFile(
                    e.Data,
                    out string? filePath) ||
                filePath is null)
            {
                ShowError(
                    "Drop one supported WAV, FLAC, MP3, or M4A/AAC file.");
                return;
            }

            _ = LoadAudioFileAsync(filePath);
        }

        private async Task LoadAudioFileAsync(
            string filePath)
        {
            CancellationTokenSource cancellation = BeginOperation();

            ResetDraft();
            _selectedAudioFilePath = null;

            SelectedFileNameText.Text = Path.GetFileName(filePath);
            SelectedFilePathText.Text = Path.GetFullPath(filePath);
            MetadataCard.Visibility = Visibility.Collapsed;

            SetBusyState(true);
            SetStatus(
                "Decoding and measuring audio...",
                Brushes.DodgerBlue);

            Progress<double> progress = new(
                value =>
                    InspectionProgressBar.Value =
                        Math.Clamp(value * 100.0, 0.0, 100.0));

            try
            {
                AudioFileMetadata metadata =
                    await _audioFileInspectionService.InspectAsync(
                        filePath,
                        progress,
                        cancellation.Token);

                if (!IsCurrentOperation(cancellation))
                {
                    return;
                }

                _selectedAudioFilePath = metadata.FilePath;
                DisplayMetadata(metadata);

                SetStatus(
                    "Audio prepared. Analyze Guitar can now create the draft.",
                    Brushes.LimeGreen);
            }
            catch (OperationCanceledException)
            {
                ShowCanceledStatus(cancellation);
            }
            catch (Exception exception)
            {
                if (IsCurrentOperation(cancellation))
                {
                    MetadataCard.Visibility = Visibility.Collapsed;
                    ShowError(
                        "Tab Trainer could not decode this audio file. " +
                        exception.Message);
                }
            }
            finally
            {
                EndOperation(cancellation);
            }
        }

        private async void AnalyzeGuitarButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_selectedAudioFilePath is null)
            {
                return;
            }

            CancellationTokenSource cancellation = BeginOperation();
            ResetDraft();
            SetBusyState(true);

            SetStatus(
                "Finding stable guitar pitches and building a six-string draft...",
                Brushes.DodgerBlue);

            Progress<double> progress = new(
                value =>
                    InspectionProgressBar.Value =
                        Math.Clamp(value * 92.0, 0.0, 92.0));

            try
            {
                GuitarTabDraft draft =
                    await _guitarTranscriptionService.TranscribeAsync(
                        _selectedAudioFilePath,
                        progress,
                        cancellation.Token);

                cancellation.Token.ThrowIfCancellationRequested();

                SetStatus(
                    "Rendering the synthesized guitar reference...",
                    Brushes.DodgerBlue);

                _previewWaveData = await Task.Run(
                    () => GuitarTabPlaybackService.RenderWave(
                        draft,
                        cancellation.Token),
                    cancellation.Token);

                if (!IsCurrentOperation(cancellation))
                {
                    return;
                }

                _draft = draft;
                _draft.Notes.CollectionChanged += DraftNotes_CollectionChanged;
                DraftNotesGrid.ItemsSource = draft.Notes;
                DraftReviewCard.Visibility = Visibility.Visible;
                UpdateDraftSummary();

                InspectionProgressBar.Value = 100.0;
                SetStatus(
                    $"Draft ready: {draft.Notes.Count:N0} notes at " +
                    $"{draft.Tempo} BPM. Review low-confidence notes before export.",
                    Brushes.LimeGreen);
            }
            catch (OperationCanceledException)
            {
                ShowCanceledStatus(cancellation);
            }
            catch (Exception exception)
            {
                if (IsCurrentOperation(cancellation))
                {
                    ShowError(
                        "Guitar analysis could not create a draft. " +
                        exception.Message);
                }
            }
            finally
            {
                EndOperation(cancellation);
            }
        }

        private async void PlayDraftButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_draft is null)
            {
                return;
            }

            if (_guitarTabPlaybackService.IsPlaying)
            {
                _guitarTabPlaybackService.Pause();
                PlayDraftButton.Content = "Play";
                SetStatus(
                    "Synthesized guitar preview paused",
                    Brushes.Gold);
                return;
            }

            try
            {
                await EnsurePreviewLoadedAsync();

                _guitarTabPlaybackService.Play();
                PlayDraftButton.Content = "Pause";
                StopDraftButton.IsEnabled = true;

                SetStatus(
                    "Playing synthesized guitar draft",
                    Brushes.DodgerBlue);
            }
            catch (OperationCanceledException)
            {
                SetStatus(
                    "Synthesized guitar refresh canceled",
                    Brushes.Gold);
            }
            catch (Exception exception)
            {
                ShowError(
                    "The synthesized preview could not start. " +
                    exception.Message);
            }
        }

        private void StopDraftButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _guitarTabPlaybackService.Stop();
            PlayDraftButton.Content = "Play";
            UpdatePlaybackPosition(0.0);

            SetStatus(
                "Synthesized guitar preview stopped",
                Brushes.White);
        }

        private void PlaybackPositionSlider_ValueChanged(
            object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingPlaybackPosition ||
                !_isPreviewLoaded ||
                (!PlaybackPositionSlider.IsMouseCaptureWithin &&
                 !PlaybackPositionSlider.IsKeyboardFocusWithin))
            {
                return;
            }

            _guitarTabPlaybackService.PositionSeconds = e.NewValue;
            UpdatePlaybackTimeText(e.NewValue);
        }

        private void ExportGuitarProButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_draft is null)
            {
                return;
            }

            DraftNotesGrid.CommitEdit(
                DataGridEditingUnit.Cell,
                exitEditingMode: true);

            SaveFileDialog dialog = new()
            {
                Title = "Export Extracted Guitar Tab",
                Filter = "Guitar Pro 7+ files (*.gp)|*.gp",
                DefaultExt = ".gp",
                AddExtension = true,
                FileName = GetSafeExportFileName(_draft.Title) + ".gp"
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                _guitarTabScoreService.ExportGuitarPro(
                    _draft,
                    dialog.FileName);

                SetStatus(
                    $"Guitar Pro draft saved to {Path.GetFileName(dialog.FileName)}",
                    Brushes.LimeGreen);

                MessageBox.Show(
                    this,
                    "The editable extraction draft was exported as a Guitar Pro 7+ .gp file.",
                    "Tab Extractor",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                ShowError(
                    "The Guitar Pro file could not be exported. " +
                    exception.Message);
            }
        }

        private void OpenInTrainerButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_draft is null)
            {
                return;
            }

            DraftNotesGrid.CommitEdit(
                DataGridEditingUnit.Cell,
                exitEditingMode: true);

            ExtractedSong = _guitarTabScoreService.BuildSong(_draft);
            DialogResult = true;
        }

        private async Task EnsurePreviewLoadedAsync()
        {
            if (_draft is null)
            {
                throw new InvalidOperationException(
                    "Analyze an audio file before playing a preview.");
            }

            DraftNotesGrid.CommitEdit(
                DataGridEditingUnit.Cell,
                exitEditingMode: true);

            if (_previewWaveData is null)
            {
                CancellationTokenSource cancellation = BeginOperation();
                SetBusyState(true);
                SetStatus(
                    "Refreshing synthesized guitar after draft edits...",
                    Brushes.DodgerBlue);

                try
                {
                    _previewWaveData = await Task.Run(
                        () => GuitarTabPlaybackService.RenderWave(
                            _draft,
                            cancellation.Token),
                        cancellation.Token);
                }
                finally
                {
                    EndOperation(cancellation);
                }
            }

            if (_isPreviewLoaded)
            {
                return;
            }

            _guitarTabPlaybackService.LoadWave(_previewWaveData);
            _isPreviewLoaded = true;

            PlaybackPositionSlider.Maximum = Math.Max(
                0.1,
                _guitarTabPlaybackService.DurationSeconds);

            PlaybackPositionSlider.IsEnabled = true;
            StopDraftButton.IsEnabled = true;
            UpdatePlaybackPosition(0.0);
        }

        private void DraftNotesGrid_CellEditEnding(
            object sender,
            DataGridCellEditEndingEventArgs e)
        {
            Dispatcher.BeginInvoke(
                () =>
                {
                    InvalidatePreview();
                    DraftNotesGrid.Items.Refresh();
                    UpdateDraftSummary();
                },
                DispatcherPriority.Background);
        }

        private void DraftNotes_CollectionChanged(
            object? sender,
            NotifyCollectionChangedEventArgs e)
        {
            InvalidatePreview();
            UpdateDraftSummary();
        }

        private void InvalidatePreview()
        {
            if (_isPreviewLoaded)
            {
                _guitarTabPlaybackService.Stop();
            }

            _previewWaveData = null;
            _isPreviewLoaded = false;
            PlaybackPositionSlider.IsEnabled = false;
            PlayDraftButton.Content = "Play";
        }

        private void PlaybackTimer_Tick(
            object? sender,
            EventArgs e)
        {
            if (!_isPreviewLoaded)
            {
                return;
            }

            UpdatePlaybackPosition(
                _guitarTabPlaybackService.PositionSeconds);

            if (!_guitarTabPlaybackService.IsPlaying &&
                !_guitarTabPlaybackService.IsPaused)
            {
                PlayDraftButton.Content = "Play";
            }
        }

        private void GuitarTabPlaybackService_PlaybackStopped(
            object? sender,
            EventArgs e)
        {
            Dispatcher.BeginInvoke(
                () =>
                {
                    PlayDraftButton.Content = "Play";
                    UpdatePlaybackPosition(
                        _guitarTabPlaybackService.PositionSeconds);
                });
        }

        private void UpdatePlaybackPosition(
            double positionSeconds)
        {
            _isUpdatingPlaybackPosition = true;

            try
            {
                PlaybackPositionSlider.Value = Math.Clamp(
                    positionSeconds,
                    PlaybackPositionSlider.Minimum,
                    PlaybackPositionSlider.Maximum);

                UpdatePlaybackTimeText(positionSeconds);
            }
            finally
            {
                _isUpdatingPlaybackPosition = false;
            }
        }

        private void UpdatePlaybackTimeText(
            double positionSeconds)
        {
            PlaybackTimeText.Text =
                $"{FormatPlaybackTime(positionSeconds)} / " +
                $"{FormatPlaybackTime(_guitarTabPlaybackService.DurationSeconds)}";
        }

        private void UpdateDraftSummary()
        {
            if (_draft is null)
            {
                return;
            }

            _draft.AverageConfidence = _draft.Notes.Count > 0
                ? _draft.Notes.Average(note => note.Confidence)
                : 0.0;

            DraftSummaryText.Text =
                $"{_draft.Notes.Count:N0} notes  •  " +
                $"{_draft.Tempo} BPM  •  " +
                $"{_draft.AverageConfidence * 100.0:0}% average confidence";
        }

        private void DisplayMetadata(
            AudioFileMetadata metadata)
        {
            FormatValueText.Text = metadata.FormatName;
            DurationValueText.Text = FormatDuration(metadata.Duration);
            FileSizeValueText.Text = FormatFileSize(metadata.FileSizeBytes);
            SampleRateValueText.Text =
                $"{metadata.SampleRate / 1000.0:0.0} kHz";

            ChannelsValueText.Text = metadata.ChannelCount switch
            {
                1 => "Mono",
                2 => "Stereo",
                _ => $"{metadata.ChannelCount} channels"
            };

            SignalValueText.Text =
                $"{metadata.RmsLevelPercent:0.0}% RMS / " +
                $"{metadata.PeakLevelPercent:0.0}% peak";

            MetadataCard.Visibility = Visibility.Visible;
            InspectionProgressBar.Value = 100.0;
        }

        private bool TryGetDroppedAudioFile(
            IDataObject data,
            out string? filePath)
        {
            filePath = null;

            if (!data.GetDataPresent(DataFormats.FileDrop) ||
                data.GetData(DataFormats.FileDrop) is not
                    string[] droppedFiles ||
                droppedFiles.Length != 1)
            {
                return false;
            }

            string candidate = droppedFiles[0];

            if (!_audioFileInspectionService.CanInspect(candidate))
            {
                return false;
            }

            filePath = candidate;
            return true;
        }

        private CancellationTokenSource BeginOperation()
        {
            CancelOperation();

            CancellationTokenSource cancellation = new();
            _operationCancellation = cancellation;
            return cancellation;
        }

        private bool IsCurrentOperation(
            CancellationTokenSource cancellation)
        {
            return !_isClosing &&
                ReferenceEquals(_operationCancellation, cancellation);
        }

        private void EndOperation(
            CancellationTokenSource cancellation)
        {
            if (ReferenceEquals(_operationCancellation, cancellation))
            {
                _operationCancellation = null;
                SetBusyState(false);
            }

            cancellation.Dispose();
        }

        private void ShowCanceledStatus(
            CancellationTokenSource cancellation)
        {
            if (IsCurrentOperation(cancellation))
            {
                SetStatus(
                    "Tab Extractor operation canceled",
                    Brushes.Gold);
            }
        }

        private void SetBusyState(
            bool isBusy)
        {
            CancelButton.IsEnabled = isBusy;
            DropTargetBorder.IsEnabled = !isBusy;
            AnalyzeGuitarButton.IsEnabled =
                !isBusy && _selectedAudioFilePath is not null;

            bool hasDraft = !isBusy && _draft is not null;
            PlayDraftButton.IsEnabled = hasDraft;
            ExportGuitarProButton.IsEnabled = hasDraft;
            OpenInTrainerButton.IsEnabled = hasDraft;

            if (isBusy)
            {
                InspectionProgressBar.Value = 0.0;
            }
        }

        private void ResetDraft()
        {
            if (_draft is not null)
            {
                _draft.Notes.CollectionChanged -=
                    DraftNotes_CollectionChanged;
            }

            if (_isPreviewLoaded)
            {
                _guitarTabPlaybackService.Stop();
            }

            _draft = null;
            _previewWaveData = null;
            _isPreviewLoaded = false;
            DraftNotesGrid.ItemsSource = null;
            DraftReviewCard.Visibility = Visibility.Collapsed;
            PlaybackPositionSlider.IsEnabled = false;
            PlaybackPositionSlider.Value = 0.0;
            PlaybackTimeText.Text = "0:00 / 0:00";
            PlayDraftButton.Content = "Play";
            SetBusyState(false);
        }

        private void SetStatus(
            string message,
            Brush indicatorBrush)
        {
            StatusText.Text = message;
            StatusIndicator.Fill = indicatorBrush;
        }

        private void ShowError(
            string message)
        {
            SetStatus(message, Brushes.OrangeRed);

            MessageBox.Show(
                this,
                message,
                "Tab Extractor",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        private void CancelButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            CancelOperation();
        }

        private void CloseButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            Close();
        }

        private void TabExtractorWindow_Closing(
            object? sender,
            CancelEventArgs e)
        {
            _isClosing = true;
            CancelOperation();
            _playbackTimer.Stop();
            _playbackTimer.Tick -= PlaybackTimer_Tick;
            _guitarTabPlaybackService.PlaybackStopped -=
                GuitarTabPlaybackService_PlaybackStopped;
            _guitarTabPlaybackService.Dispose();
        }

        private void CancelOperation()
        {
            _operationCancellation?.Cancel();
        }

        private static string FormatDuration(
            TimeSpan duration)
        {
            return duration.TotalHours >= 1.0
                ? duration.ToString(@"h\:mm\:ss")
                : duration.ToString(@"m\:ss\.ff");
        }

        private static string FormatPlaybackTime(
            double timeSeconds)
        {
            TimeSpan time = TimeSpan.FromSeconds(
                Math.Max(0.0, timeSeconds));

            return time.TotalHours >= 1.0
                ? time.ToString(@"h\:mm\:ss")
                : time.ToString(@"m\:ss");
        }

        private static string FormatFileSize(
            long fileSizeBytes)
        {
            const double bytesPerMegabyte = 1024.0 * 1024.0;

            if (fileSizeBytes >= bytesPerMegabyte)
            {
                return $"{fileSizeBytes / bytesPerMegabyte:0.0} MB";
            }

            const double bytesPerKilobyte = 1024.0;
            return $"{fileSizeBytes / bytesPerKilobyte:0.0} KB";
        }

        private static string GetSafeExportFileName(
            string title)
        {
            char[] invalidCharacters = Path.GetInvalidFileNameChars();
            string safeName = new(
                (title ?? string.Empty)
                    .Where(character =>
                        !invalidCharacters.Contains(character))
                    .ToArray());

            return string.IsNullOrWhiteSpace(safeName)
                ? "extracted-guitar"
                : safeName.Trim();
        }
    }
}
