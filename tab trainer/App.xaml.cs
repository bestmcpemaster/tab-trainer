using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using tab_trainer.Models;
using tab_trainer.Services;

namespace tab_trainer
{
    /// <summary>
    /// Application startup plus hidden deterministic diagnostics used by the
    /// development smoke suite.
    /// </summary>
    public partial class App : Application
    {
        protected override async void OnStartup(
            StartupEventArgs e)
        {
            int transcriptionDiagnosticIndex = Array.FindIndex(
                e.Args,
                argument => string.Equals(
                    argument,
                    "--local-transcription-diagnostic",
                    StringComparison.OrdinalIgnoreCase));

            if (transcriptionDiagnosticIndex >= 0)
            {
                try
                {
                    if (transcriptionDiagnosticIndex + 1 >= e.Args.Length)
                    {
                        throw new ArgumentException(
                            "--local-transcription-diagnostic requires an audio path.");
                    }

                    GuitarTabDraft draft =
                        await new GuitarTranscriptionService()
                            .TranscribeAsync(
                                e.Args[transcriptionDiagnosticIndex + 1],
                                new GuitarTranscriptionOptions
                                {
                                    AnalysisMode = GuitarAnalysisMode.FastLocal,
                                    Quantization = GuitarRhythmQuantization
                                        .PreservePerformance,
                                    PreferModelBackedAnalysis = false
                                },
                                progress: null,
                                CancellationToken.None);

                    Console.WriteLine(JsonSerializer.Serialize(
                        draft.Notes.Select(note => new
                        {
                            note.StartTimeSeconds,
                            note.DurationSeconds,
                            note.MidiNote,
                            note.NoteName,
                            note.StringNumber,
                            note.Fret,
                            note.Confidence,
                            note.TimingConfidence,
                            note.OnsetStrength,
                            note.PickAttackStrength
                        }),
                        new JsonSerializerOptions
                        {
                            WriteIndented = true
                        }));

                    Shutdown(0);
                }
                catch (Exception exception)
                {
                    Console.WriteLine(
                        "local-transcription-diagnostic failed " + exception);
                    Shutdown(1);
                }

                return;
            }

            int timingDiagnosticIndex = Array.FindIndex(
                e.Args,
                argument => string.Equals(
                    argument,
                    "--song-timing-diagnostic",
                    StringComparison.OrdinalIgnoreCase));

            if (timingDiagnosticIndex >= 0)
            {
                try
                {
                    if (timingDiagnosticIndex + 1 >= e.Args.Length)
                    {
                        throw new ArgumentException(
                            "--song-timing-diagnostic requires an audio path.");
                    }

                    GuitarSongTimingDiagnostic report =
                        await new GuitarTranscriptionService()
                            .DiagnoseTimingAsync(
                                e.Args[timingDiagnosticIndex + 1],
                                CancellationToken.None);

                    Console.WriteLine(JsonSerializer.Serialize(
                        report,
                        new JsonSerializerOptions
                        {
                            WriteIndented = true
                        }));
                    Shutdown(0);
                }
                catch (Exception exception)
                {
                    Console.WriteLine(
                        "song-timing-diagnostic failed " + exception);
                    Shutdown(1);
                }

                return;
            }

            if (e.Args.Contains(
                    "--progress-bridge-smoke",
                    StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    GuitarModelProgressSmokeReport report =
                        await new GuitarModelTranscriptionService()
                            .RunProgressProtocolSmokeAsync(
                                CancellationToken.None);

                    Console.WriteLine(
                        $"progress-bridge-smoke passed={report.Passed} " +
                        $"events={report.EventCount} " +
                        $"message=\"{report.Message}\"");
                    Shutdown(report.Passed ? 0 : 1);
                }
                catch (Exception exception)
                {
                    Console.WriteLine(
                        "progress-bridge-smoke passed=False " +
                        exception);
                    Shutdown(1);
                }

                return;
            }

            if (e.Args.Contains(
                    "--model-bridge-smoke",
                    StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string samplePath = Path.Combine(
                        AppContext.BaseDirectory,
                        "Assets",
                        "GuitarSamples",
                        "Emily",
                        "notes",
                        "a4_mf_rr1.wav");

                    GuitarTabDraft draft =
                        await new GuitarTranscriptionService()
                            .TranscribeAsync(
                                samplePath,
                                new GuitarTranscriptionOptions
                                {
                                    AnalysisMode =
                                        GuitarAnalysisMode.HighAccuracy,
                                    Quantization =
                                        GuitarRhythmQuantization
                                            .PreservePerformance,
                                    PreferModelBackedAnalysis = true
                                },
                                progress: null,
                                CancellationToken.None);

                    bool passed =
                        draft.UsedModelBackedAnalysis &&
                        draft.Notes.Count == 1 &&
                        draft.Notes[0].MidiNote == 69;

                    Console.WriteLine(
                        $"model-bridge-smoke passed={passed} " +
                        $"engine=\"{draft.AnalysisDescription}\" " +
                        $"notes={draft.Notes.Count} " +
                        $"midi={(draft.Notes.Count > 0 ? draft.Notes[0].MidiNote : -1)} " +
                        $"string={(draft.Notes.Count > 0 ? draft.Notes[0].StringNumber : -1)} " +
                        $"fret={(draft.Notes.Count > 0 ? draft.Notes[0].Fret : -1)}");

                    Shutdown(passed ? 0 : 1);
                }
                catch (Exception exception)
                {
                    Console.WriteLine(
                        "model-bridge-smoke passed=False " +
                        exception);

                    Shutdown(1);
                }

                return;
            }

            if (e.Args.Contains(
                    "--tab-extractor-window-smoke",
                    StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    TabExtractorWindow window = new()
                    {
                        ShowInTaskbar = false,
                        WindowStyle = WindowStyle.None,
                        Left = -10000,
                        Top = -10000,
                        Opacity = 0.0
                    };

                    window.Show();
                    window.UpdateLayout();
                    window.Close();

                    Console.WriteLine(
                        "tab-extractor-window-smoke passed=True");

                    Shutdown(0);
                }
                catch (Exception exception)
                {
                    Console.WriteLine(
                        "tab-extractor-window-smoke passed=False " +
                        exception);

                    Shutdown(1);
                }

                return;
            }

            if (e.Args.Contains(
                    "--transcription-smoke",
                    StringComparer.OrdinalIgnoreCase))
            {
                GuitarTranscriptionRegressionReport report =
                    GuitarTranscriptionRegressionSuite.Run();

                Console.WriteLine(
                    $"transcription-smoke passed={report.Passed} " +
                    $"tempo={report.EstimatedTempo} " +
                    $"onsets={report.DetectedOnsetCount} " +
                    $"aligned={report.AlignedOnsetCount} " +
                    $"meanOnsetErrorMs={report.MeanOnsetErrorMilliseconds:0.0} " +
                    $"straight={report.StraightQuantizationPassed} " +
                    $"straightError={report.StraightTimingErrorSeconds:0.000} " +
                    $"triplet={report.TripletQuantizationPassed} " +
                    $"tripletError={report.TripletTimingErrorSeconds:0.000} " +
                    $"tripletGrid={report.TripletGridName} " +
                    $"preserve={report.PreserveTimingPassed} " +
                    $"verification={report.VerificationPassed} " +
                    $"wholeSong={report.WholeSongConfidence:0.000} " +
                    $"minimumNote={report.MinimumNoteConfidence:0.000} " +
                    $"minimumSilence={report.MinimumSilenceConfidence:0.000} " +
                    $"exportAnchored={report.ExportStartsAtFirstNote} " +
                    $"wrongPitchRejected={report.WrongPitchRejected} " +
                    $"missingNoteRejected={report.MissingNoteRejected} " +
                    $"refinement={report.RefinementPassed} " +
                    $"hybridRecovery={report.HybridRecoveryPassed} " +
                    $"timelineNormalization={report.TimelineNormalizationPassed} " +
                    $"repeatedPitchChain={report.RepeatedPitchChainPassed} " +
                    $"pitchCorrection={report.PitchCorrectionPassed} " +
                    $"breakdown=\"{report.MinimumNoteBreakdown}\"");

                Shutdown(report.Passed ? 0 : 1);
                return;
            }

            base.OnStartup(e);
        }
    }
}
