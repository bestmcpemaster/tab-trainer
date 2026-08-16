using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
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

        private readonly GuitarTranscriptionFeedbackService
            _guitarTranscriptionFeedbackService = new();

        private readonly GuitarTranscriptionVerificationService
            _guitarTranscriptionVerificationService = new();

        private readonly DispatcherTimer _playbackTimer;
        private readonly Stopwatch _analysisStopwatch = new();
        private readonly Queue<string> _analysisDebugEntries = new();

        private CancellationTokenSource? _operationCancellation;
        private GuitarTabDraft? _draft;
        private GuitarTranscriptionBaseline? _feedbackBaseline;
        private string? _selectedAudioFilePath;
        private byte[]? _previewWaveData;
        private bool _isPreviewLoaded;
        private bool _isUpdatingPlaybackPosition;
        private bool _isClosing;
        private string? _lastAnalysisDebugSignature;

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

            _ = UpdateModelAvailabilityAsync();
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
                HighAccuracyCheckBox.IsChecked == true
                    ? "Running High Accuracy guitar timing and transcription..."
                    : "Running fast local guitar transcription...",
                Brushes.DodgerBlue);

            StartAnalysisDiagnostics();

            Progress<double> progress = new(
                value =>
                    InspectionProgressBar.Value =
                        Math.Clamp(value * 92.0, 0.0, 92.0));

            Progress<GuitarTranscriptionProgress> detailedProgress = new(
                value => ReportTranscriptionProgress(value));

            try
            {
                GuitarTranscriptionOptions options = new()
                {
                    AnalysisMode = HighAccuracyCheckBox.IsChecked == true
                        ? GuitarAnalysisMode.HighAccuracy
                        : GuitarAnalysisMode.FastLocal,
                    Quantization = RhythmQuantizationComboBox.SelectedIndex switch
                    {
                        1 => GuitarRhythmQuantization.PreservePerformance,
                        2 => GuitarRhythmQuantization.StrictSixteenth,
                        _ => GuitarRhythmQuantization.Adaptive
                    },
                    PreferModelBackedAnalysis = true
                };

                GuitarTabDraft draft =
                    await _guitarTranscriptionService.TranscribeAsync(
                        _selectedAudioFilePath,
                        options,
                        progress,
                        detailedProgress,
                        cancellation.Token);

                cancellation.Token.ThrowIfCancellationRequested();

                GuitarTimelineNormalizationSummary timeline =
                    GuitarTranscriptionService.NormalizeMusicalTimeline(
                        draft);

                string timelineSummary = timeline.Changed
                    ? $"Musical boundaries removed " +
                      $"{timeline.RemovedLeadingNoteCount} lead-in and " +
                      $"{timeline.RemovedTrailingNoteCount} trailing " +
                      $"{(timeline.RemovedTrailingNoteCount == 1 ? "note" : "notes")}; " +
                      $"trimmed {timeline.SourceOffsetSeconds:0.0}s from the start " +
                      $"and {timeline.RemovedTrailingSeconds:0.0}s from the end."
                    : string.Empty;

                if (timeline.Changed)
                {
                    UpdateAnalysisDiagnostics(
                        0.92,
                        "Normalizing musical boundaries",
                        timelineSummary);
                }

                SetStatus(
                    "Rendering the synthesized guitar reference...",
                    Brushes.DodgerBlue);

                UpdateAnalysisDiagnostics(
                    0.92,
                    "Rendering synthesized reference",
                    "Generating the Les Paul-style verification audio");

                _previewWaveData = await Task.Run(
                    () => GuitarTabPlaybackService.RenderWave(
                        draft,
                        cancellation.Token),
                    cancellation.Token);

                SetStatus(
                    "Listening back to the source and checking every note and silence region...",
                    Brushes.DodgerBlue);

                Progress<double> verificationProgress = new(
                    value =>
                    {
                        InspectionProgressBar.Value = Math.Clamp(
                            92.0 + value * 4.0,
                            92.0,
                            96.0);

                        UpdateAnalysisDiagnostics(
                            0.92 + value * 0.04,
                            "First listen-back verification",
                            "Comparing every note and silence region against the source");
                    });

                GuitarTranscriptionVerificationReport verification =
                    await _guitarTranscriptionVerificationService.VerifyAsync(
                        _selectedAudioFilePath,
                        draft,
                        _previewWaveData,
                        verificationProgress,
                        cancellation.Token,
                        draft.VerificationSourceWaveData);

                const int maximumRefinementPasses = 3;
                List<string> refinementSummaries = new();

                for (int passIndex = 0;
                     passIndex < maximumRefinementPasses;
                     passIndex++)
                {
                    GuitarTranscriptionRefinementSummary refinement =
                        _guitarTranscriptionVerificationService
                            .RefineDraft(draft);

                    if (!refinement.Changed)
                    {
                        break;
                    }

                    cancellation.Token.ThrowIfCancellationRequested();

                    string passSummary =
                        $"Refinement pass {passIndex + 1} removed " +
                        $"{refinement.RemovedNoteCount} contradicted " +
                        $"{(refinement.RemovedNoteCount == 1 ? "note" : "notes")}, " +
                        $"corrected {refinement.CorrectedPitchCount} " +
                        $"{(refinement.CorrectedPitchCount == 1 ? "pitch" : "pitches")}, " +
                        $"merged {refinement.MergedContinuationCount} unverified " +
                        $"{(refinement.MergedContinuationCount == 1 ? "retrigger" : "retriggers")}, " +
                        $"accepted {refinement.AcceptedSilenceCount} " +
                        $"{(refinement.AcceptedSilenceCount == 1 ? "silence decision" : "silence decisions")}, " +
                        $"and cleared {refinement.ClearedBendCount} unsupported " +
                        $"{(refinement.ClearedBendCount == 1 ? "bend" : "bends")}." +
                        (refinement.RemovedTrailingNoteCount > 0
                            ? $" Listen-back ending cleanup removed " +
                              $"{refinement.RemovedTrailingNoteCount} uncertain " +
                              $"trailing notes and shortened the draft by " +
                              $"{refinement.RemovedTrailingSeconds:0.0}s."
                            : string.Empty);

                    refinementSummaries.Add(passSummary);

                    SetStatus(
                        $"Refining notes (pass {passIndex + 1} of " +
                        $"{maximumRefinementPasses})...",
                        Brushes.DodgerBlue);

                    double passProgressStart =
                        0.96 + passIndex *
                        (0.04 / maximumRefinementPasses);

                    double passProgressLength =
                        0.04 / maximumRefinementPasses;

                    UpdateAnalysisDiagnostics(
                        passProgressStart,
                        $"Automatic refinement pass {passIndex + 1}",
                        passSummary);

                    _previewWaveData = await Task.Run(
                        () => GuitarTabPlaybackService.RenderWave(
                            draft,
                            cancellation.Token),
                        cancellation.Token);

                    Progress<double> refinementVerificationProgress = new(
                        value =>
                        {
                            double overallProgress =
                                passProgressStart +
                                value * passProgressLength;

                            InspectionProgressBar.Value = Math.Clamp(
                                overallProgress * 100.0,
                                96.0,
                                100.0);

                            UpdateAnalysisDiagnostics(
                                overallProgress,
                                $"Listen-back pass {passIndex + 2}",
                                "Rechecking corrected pitches, note boundaries, and silence regions against the source");
                        });

                    verification = await
                        _guitarTranscriptionVerificationService.VerifyAsync(
                            _selectedAudioFilePath,
                            draft,
                            _previewWaveData,
                            refinementVerificationProgress,
                            cancellation.Token,
                            draft.VerificationSourceWaveData);

                    if (verification.Passed)
                    {
                        break;
                    }
                }

                string refinementSummary = string.Join(
                    " ",
                    refinementSummaries);

                if (!IsCurrentOperation(cancellation))
                {
                    return;
                }

                _draft = draft;
                _feedbackBaseline =
                    _guitarTranscriptionFeedbackService.CaptureBaseline(
                        draft);
                _draft.Notes.CollectionChanged += DraftNotes_CollectionChanged;
                DraftNotesGrid.ItemsSource = draft.Notes;
                DraftReviewCard.Visibility = Visibility.Visible;
                UpdateDraftSummary();

                InspectionProgressBar.Value = 100.0;
                string finalVerificationSummary = string.Join(
                    " ",
                    new[]
                    {
                        verification.Summary,
                        timelineSummary,
                        refinementSummary
                    }.Where(value =>
                        !string.IsNullOrWhiteSpace(value)));

                UpdateAnalysisDiagnostics(
                    1.0,
                    "Extraction workflow complete",
                    finalVerificationSummary);
                _analysisStopwatch.Stop();

                if (verification.Passed)
                {
                    SetStatus(
                        finalVerificationSummary,
                        Brushes.LimeGreen);
                }
                else
                {
                    string modelAdvice = draft.UsedModelBackedAnalysis
                        ? string.Empty
                        : " Install the optional AI runtime for the strongest mixed-song analysis.";

                    SetStatus(
                        finalVerificationSummary + modelAdvice,
                        Brushes.OrangeRed);
                }
            }
            catch (OperationCanceledException)
            {
                if (IsCurrentOperation(cancellation))
                {
                    UpdateAnalysisDiagnostics(
                        InspectionProgressBar.Value / 100.0,
                        "Analysis canceled",
                        "The active AI worker was stopped.");
                    _analysisStopwatch.Stop();
                }

                ShowCanceledStatus(cancellation);
            }
            catch (Exception exception)
            {
                if (IsCurrentOperation(cancellation))
                {
                    UpdateAnalysisDiagnostics(
                        InspectionProgressBar.Value / 100.0,
                        "Analysis failed",
                        exception.Message);
                    _analysisStopwatch.Stop();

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

        private void StartAnalysisDiagnostics()
        {
            _analysisStopwatch.Restart();
            _analysisDebugEntries.Clear();
            _lastAnalysisDebugSignature = null;
            AnalysisDebugLogTextBox.Clear();

            UpdateAnalysisDiagnostics(
                0.0,
                "Starting extraction workflow",
                "Preparing the selected audio and analysis settings");
        }

        private void ReportTranscriptionProgress(
            GuitarTranscriptionProgress progress)
        {
            UpdateAnalysisDiagnostics(
                Math.Clamp(progress.Fraction * 0.92, 0.0, 0.92),
                progress.Stage,
                progress.Detail,
                progress.CompletedUnits,
                progress.TotalUnits,
                progress.ProcessId,
                progress.CpuTimeSeconds,
                progress.WorkingSetBytes,
                progress.WorkerElapsedSeconds);
        }

        private void UpdateAnalysisDiagnostics(
            double workflowFraction,
            string stage,
            string detail,
            int? completedUnits = null,
            int? totalUnits = null,
            int? processId = null,
            double cpuTimeSeconds = 0.0,
            long workingSetBytes = 0,
            double workerElapsedSeconds = 0.0)
        {
            workflowFraction = Math.Clamp(workflowFraction, 0.0, 1.0);
            double percent = workflowFraction * 100.0;

            InspectionProgressBar.Value = percent;
            AnalysisDebugProgressBar.Value = percent;
            AnalysisDebugStageText.Text = stage;
            AnalysisDebugPercentText.Text =
                $"{percent:0.0}% of extraction workflow";
            AnalysisDebugDetailText.Text = string.IsNullOrWhiteSpace(detail)
                ? "No additional detail"
                : detail;

            AnalysisDebugWorkText.Text =
                completedUnits.HasValue && totalUnits.HasValue
                    ? $"Work item: {completedUnits.Value:N0} of {totalUnits.Value:N0}"
                    : "Work item: stage-level progress";

            string workerMemory = workingSetBytes > 0
                ? $"{workingSetBytes / 1048576.0:0.0} MB RAM"
                : "RAM sampling unavailable";

            AnalysisDebugProcessText.Text = processId.HasValue
                ? $"Worker PID {processId.Value} | CPU {cpuTimeSeconds:0.0}s | {workerMemory}"
                : "Worker: in-process .NET analysis";

            string workerElapsed = workerElapsedSeconds > 0.0
                ? $" | AI worker {TimeSpan.FromSeconds(workerElapsedSeconds):mm\\:ss}"
                : string.Empty;

            AnalysisDebugElapsedText.Text =
                $"Elapsed: {_analysisStopwatch.Elapsed:mm\\:ss}{workerElapsed}";

            SetStatus($"{stage} — {percent:0.0}%", Brushes.DodgerBlue);

            string signature = string.Join(
                "|",
                stage,
                detail,
                completedUnits,
                totalUnits);

            if (string.Equals(
                    signature,
                    _lastAnalysisDebugSignature,
                    StringComparison.Ordinal))
            {
                return;
            }

            _lastAnalysisDebugSignature = signature;
            string work = completedUnits.HasValue && totalUnits.HasValue
                ? $" [{completedUnits.Value}/{totalUnits.Value}]"
                : string.Empty;
            string timestamp = _analysisStopwatch.Elapsed.ToString(
                @"mm\:ss\.fff");

            _analysisDebugEntries.Enqueue(
                $"{timestamp}  " +
                $"{percent,5:0.0}%  {stage}{work}" +
                (string.IsNullOrWhiteSpace(detail)
                    ? string.Empty
                    : $" — {detail}"));

            while (_analysisDebugEntries.Count > 250)
            {
                _analysisDebugEntries.Dequeue();
            }

            AnalysisDebugLogTextBox.Text = string.Join(
                Environment.NewLine,
                _analysisDebugEntries);
            AnalysisDebugLogTextBox.ScrollToEnd();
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

        private async void VerifyDraftButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_draft is null || _selectedAudioFilePath is null)
            {
                return;
            }

            DraftNotesGrid.CommitEdit(
                DataGridEditingUnit.Cell,
                exitEditingMode: true);

            CancellationTokenSource cancellation = BeginOperation();
            SetBusyState(true);
            SetStatus(
                "Rendering the edited draft for listen-back verification...",
                Brushes.DodgerBlue);

            try
            {
                _previewWaveData = await Task.Run(
                    () => GuitarTabPlaybackService.RenderWave(
                        _draft,
                        cancellation.Token),
                    cancellation.Token);

                SetStatus(
                    "Comparing every note and silence region with the source...",
                    Brushes.DodgerBlue);

                Progress<double> progress = new(
                    value =>
                        InspectionProgressBar.Value = Math.Clamp(
                            value * 100.0,
                            0.0,
                            100.0));

                GuitarTranscriptionVerificationReport verification =
                    await _guitarTranscriptionVerificationService.VerifyAsync(
                        _selectedAudioFilePath,
                        _draft,
                        _previewWaveData,
                        progress,
                        cancellation.Token,
                        _draft.VerificationSourceWaveData);

                if (!IsCurrentOperation(cancellation))
                {
                    return;
                }

                _isPreviewLoaded = false;
                DraftNotesGrid.Items.Refresh();
                UpdateDraftSummary();
                InspectionProgressBar.Value = 100.0;

                SetStatus(
                    verification.Summary,
                    verification.Passed
                        ? Brushes.LimeGreen
                        : Brushes.OrangeRed);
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
                        "Listen-back verification failed. " +
                        exception.Message);
                }
            }
            finally
            {
                EndOperation(cancellation);
            }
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

            if (!_draft.IsVerified)
            {
                ShowError(
                    "This draft has not passed the required 95% listen-back verification. Correct it and choose Listen Back & Verify before export.");
                return;
            }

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

        private void SaveCorrectionsButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_draft is null || _feedbackBaseline is null)
            {
                return;
            }

            DraftNotesGrid.CommitEdit(
                DataGridEditingUnit.Cell,
                exitEditingMode: true);

            try
            {
                GuitarTranscriptionFeedbackSummary summary =
                    _guitarTranscriptionFeedbackService.SaveCorrections(
                        _draft,
                        _feedbackBaseline);

                SetStatus(
                    $"Corrections saved locally: " +
                    $"{summary.TimingMeanAbsoluteErrorMilliseconds:0} ms timing error, " +
                    $"{summary.PitchCorrectionCount} pitch changes, " +
                    $"{summary.FingeringCorrectionCount} fingering changes.",
                    Brushes.LimeGreen);

                MessageBox.Show(
                    this,
                    "The correction example was saved locally. " +
                    "Tab Trainer did not copy the source audio.\n\n" +
                    summary.FilePath,
                    "Tab Extractor Feedback",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                ShowError(
                    "The local correction example could not be saved. " +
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

            if (!_draft.IsVerified)
            {
                ShowError(
                    "This draft has not passed the required 95% listen-back verification. Correct it and choose Listen Back & Verify first.");
                return;
            }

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
            MarkDraftUnverified();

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
            MarkDraftUnverified();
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

        private void MarkDraftUnverified()
        {
            if (_draft is null)
            {
                return;
            }

            _draft.IsVerified = false;
            _draft.VerificationSummary =
                "Draft changed; listen-back verification is required again.";

            foreach (GuitarTabNoteDraft note in _draft.Notes)
            {
                note.VerificationConfidence = 0.0;
            }

            ExportGuitarProButton.IsEnabled = false;
            OpenInTrainerButton.IsEnabled = false;
            VerifyDraftButton.IsEnabled = true;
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

            _draft.AverageTimingConfidence = _draft.Notes.Count > 0
                ? _draft.Notes.Average(note => note.TimingConfidence)
                : 0.0;

            DraftSummaryText.Text =
                $"{_draft.Notes.Count:N0} notes  •  " +
                $"{_draft.Tempo} BPM  •  " +
                $"{_draft.AverageConfidence * 100.0:0}% pitch  •  " +
                $"{_draft.AverageTimingConfidence * 100.0:0}% timing";

            DraftAnalysisDetailsText.Text =
                $"{_draft.AnalysisDescription} • " +
                $"verified against {_draft.VerificationSourceDescription} • " +
                $"{_draft.RhythmDescription} • " +
                $"{_draft.TempoConfidence * 100.0:0}% tempo • " +
                (_draft.IsVerified
                    ? $"VERIFIED {_draft.WholeSongConfidence * 100.0:0.0}% whole song / {_draft.SilenceConfidence * 100.0:0.0}% silence"
                    : _draft.VerificationSummary);
        }

        private async Task UpdateModelAvailabilityAsync()
        {
            try
            {
                GuitarModelAvailability availability =
                    await new GuitarModelTranscriptionService()
                        .CheckAvailabilityAsync(CancellationToken.None);

                if (_isClosing)
                {
                    return;
                }

                ModelStatusText.Text = availability.Message;
                ModelStatusText.Foreground = availability.IsAvailable
                    ? Brushes.LightGreen
                    : Brushes.Goldenrod;
            }
            catch (Exception exception)
            {
                ModelStatusText.Text =
                    "Optional AI model check failed: " + exception.Message;

                ModelStatusText.Foreground = Brushes.Goldenrod;
            }
        }

        private void AiRuntimeSetupButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            const string setupCommand =
                "python -m pip install demucs basic-pitch";

            try
            {
                Clipboard.SetText(setupCommand);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // The command is still visible in the dialog if the clipboard
                // is temporarily owned by another application.
            }

            MessageBox.Show(
                this,
                "High Accuracy can use local Demucs guitar isolation and " +
                "Spotify Basic Pitch transcription. Install a supported " +
                "64-bit Python release, then run:\n\n" +
                setupCommand +
                "\n\nThe command has been copied when the clipboard was available. " +
                "The first Demucs run downloads a large model and analysis " +
                "can take several minutes on CPU.",
                "Optional AI Runtime Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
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
            VerifyDraftButton.IsEnabled = hasDraft;
            ExportGuitarProButton.IsEnabled =
                hasDraft && _draft!.IsVerified;
            SaveCorrectionsButton.IsEnabled =
                hasDraft && _feedbackBaseline is not null;
            OpenInTrainerButton.IsEnabled =
                hasDraft && _draft!.IsVerified;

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
            _feedbackBaseline = null;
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
