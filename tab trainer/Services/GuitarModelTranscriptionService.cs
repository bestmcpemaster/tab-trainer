using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Owns the optional local Demucs and Basic Pitch process boundary. It
    /// never downloads or installs software and always returns a safe fallback
    /// result when the model runtime is unavailable.
    /// </summary>
    internal sealed class GuitarModelTranscriptionService
    {
        private const string ProgressPrefix = "TABTRAINER_PROGRESS ";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        internal async Task<GuitarModelProgressSmokeReport>
            RunProgressProtocolSmokeAsync(
                CancellationToken cancellationToken)
        {
            string? runnerPath = FindRunnerPath();
            if (runnerPath is null)
            {
                return new GuitarModelProgressSmokeReport(
                    false,
                    0,
                    "The AI bridge was not found.");
            }

            foreach (PythonCommand command in GetPythonCommands())
            {
                List<ModelProcessProgress> events = new();
                ProcessResult result = await RunProcessAsync(
                    command,
                    runnerPath,
                    new[] { "--progress-self-test" },
                    cancellationToken,
                    events.Add);

                if (result.ExitCode != 0)
                {
                    continue;
                }

                bool passed =
                    events.Count == 3 &&
                    events[0].Fraction == 0.10 &&
                    events[1].Fraction == 0.55 &&
                    events[2].Fraction == 1.0 &&
                    events.All(value => value.ProcessId > 0) &&
                    events.Zip(
                        events.Skip(1),
                        (left, right) => right.Fraction >= left.Fraction)
                        .All(value => value);

                return new GuitarModelProgressSmokeReport(
                    passed,
                    events.Count,
                    passed
                        ? "Streaming progress protocol is valid."
                        : "Progress events were missing or out of order.");
            }

            return new GuitarModelProgressSmokeReport(
                false,
                0,
                "No installed Python runtime could run the progress test.");
        }

        public async Task<GuitarModelAvailability> CheckAvailabilityAsync(
            CancellationToken cancellationToken)
        {
            string? runnerPath = FindRunnerPath();

            if (runnerPath is null)
            {
                return new GuitarModelAvailability(
                    false,
                    "The bundled AI bridge was not found.");
            }

            foreach (PythonCommand command in GetPythonCommands())
            {
                ProcessResult result = await RunProcessAsync(
                    command,
                    runnerPath,
                    new[] { "--check" },
                    cancellationToken);

                if (result.ExitCode == 0)
                {
                    bool tabCnnAvailable = result.StandardOutput.Contains(
                        "\"tabCnnAvailable\": true",
                        StringComparison.OrdinalIgnoreCase);

                    return new GuitarModelAvailability(
                        true,
                        tabCnnAvailable
                            ? "Demucs, multipass Basic Pitch, and guitar TabCNN are ready."
                            : "Demucs and multipass Basic Pitch are ready; guitar TabCNN is not installed.");
                }
            }

            return new GuitarModelAvailability(
                false,
                "Optional AI models are not installed. High Accuracy will use the improved local analyzer.");
        }

        public async Task<GuitarModelTranscriptionResult>
            TryTranscribeAsync(
                string audioFilePath,
                IProgress<double>? progress,
                CancellationToken cancellationToken,
                IProgress<GuitarTranscriptionProgress>? detailedProgress = null)
        {
            string? runnerPath = FindRunnerPath();

            if (runnerPath is null)
            {
                return GuitarModelTranscriptionResult.Unavailable(
                    "The bundled AI bridge was not found.");
            }

            string outputDirectory = Path.Combine(
                Path.GetTempPath(),
                "TabTrainerGuitarAi",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(outputDirectory);
            string outputPath = Path.Combine(outputDirectory, "notes.json");

            try
            {
                progress?.Report(0.02);
                detailedProgress?.Report(new GuitarTranscriptionProgress(
                    0.02,
                    "Checking AI runtime",
                    "Locating the managed Python environment"));

                foreach (PythonCommand command in GetPythonCommands())
                {
                    ProcessResult check = await RunProcessAsync(
                        command,
                        runnerPath,
                        new[] { "--check" },
                        cancellationToken);

                    if (check.ExitCode != 0)
                    {
                        continue;
                    }

                    progress?.Report(0.06);
                    detailedProgress?.Report(new GuitarTranscriptionProgress(
                        0.06,
                        "Starting AI worker",
                        Path.GetFileName(command.Executable)));

                    ProcessResult analysis = await RunProcessAsync(
                        command,
                        runnerPath,
                        new[]
                        {
                            "--input",
                            audioFilePath,
                            "--output",
                            outputPath
                        },
                        cancellationToken,
                        modelProgress =>
                        {
                            double mappedFraction = Math.Clamp(
                                0.06 + modelProgress.Fraction * 0.64,
                                0.06,
                                0.70);

                            progress?.Report(mappedFraction);
                            detailedProgress?.Report(
                                new GuitarTranscriptionProgress(
                                    mappedFraction,
                                    modelProgress.Stage,
                                    modelProgress.Detail,
                                    modelProgress.Completed,
                                    modelProgress.Total,
                                    modelProgress.ProcessId,
                                    modelProgress.CpuTimeSeconds,
                                    modelProgress.WorkingSetBytes,
                                    modelProgress.ElapsedSeconds));
                        });

                    if (analysis.ExitCode != 0 || !File.Exists(outputPath))
                    {
                        string detail = string.IsNullOrWhiteSpace(
                            analysis.StandardError)
                                ? analysis.StandardOutput
                                : analysis.StandardError;

                        return GuitarModelTranscriptionResult.Unavailable(
                            "The optional AI analysis failed. " +
                            TrimDiagnostic(detail));
                    }

                    await using FileStream stream = File.OpenRead(outputPath);
                    progress?.Report(0.71);
                    detailedProgress?.Report(new GuitarTranscriptionProgress(
                        0.71,
                        "Loading AI transcription",
                        "Reading and validating the model result"));

                    ModelOutput? output = await JsonSerializer
                        .DeserializeAsync<ModelOutput>(
                            stream,
                            JsonOptions,
                            cancellationToken);

                    if (output?.Notes is null || output.Notes.Count == 0)
                    {
                        return GuitarModelTranscriptionResult.Unavailable(
                            "The optional AI model did not return guitar notes.");
                    }

                    IReadOnlyList<GuitarModelNote> notes = output.Notes
                        .Where(note =>
                            note.DurationSeconds >= 0.04 &&
                            note.MidiNote is >= 40 and <= 88)
                        .Select(note =>
                        {
                            double maximumBend = note.PitchBendSemitones?
                                .DefaultIfEmpty(0.0)
                                .Max() ?? 0.0;

                            double minimumBend = note.PitchBendSemitones?
                                .DefaultIfEmpty(0.0)
                                .Min() ?? 0.0;

                            return new GuitarModelNote(
                                note.MidiNote,
                                note.StartTimeSeconds,
                                note.DurationSeconds,
                                Math.Clamp(note.Confidence, 0.0, 1.0),
                                Math.Clamp(
                                    note.DetectionEvidence,
                                    0.0,
                                    1.0),
                                Math.Clamp(note.OnsetEvidence, 0.0, 1.0),
                                Math.Clamp(note.DurationEvidence, 0.0, 1.0),
                                Math.Clamp(note.PassSupport, 0.0, 1.0),
                                Math.Clamp(note.SourceAgreement, 0.0, 1.0),
                                Math.Clamp(
                                    note.GuitarModelEvidence,
                                    0.0,
                                    1.0),
                                maximumBend * 100.0,
                                minimumBend * 100.0,
                                note.StringNumber,
                                note.Fret);
                        })
                        .ToArray();

                    progress?.Report(0.72);
                    detailedProgress?.Report(new GuitarTranscriptionProgress(
                        0.72,
                        "AI transcription loaded",
                        $"Accepted {notes.Count} model notes"));

                    byte[]? guitarStemWave = null;

                    if (!string.IsNullOrWhiteSpace(
                            output.GuitarStemFileName))
                    {
                        string stemPath = Path.Combine(
                            outputDirectory,
                            output.GuitarStemFileName);

                        if (File.Exists(stemPath))
                        {
                            guitarStemWave = await File.ReadAllBytesAsync(
                                stemPath,
                                cancellationToken);
                        }
                    }

                    return new GuitarModelTranscriptionResult(
                        true,
                        output.Engine ??
                            "Demucs + Basic Pitch",
                        string.Empty,
                        notes,
                        guitarStemWave);
                }

                return GuitarModelTranscriptionResult.Unavailable(
                    "Optional AI models are not installed. High Accuracy used the improved local analyzer.");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(outputDirectory))
                    {
                        Directory.Delete(outputDirectory, recursive: true);
                    }
                }
                catch (IOException)
                {
                    // A locked temporary model file can be cleaned by the OS.
                }
                catch (UnauthorizedAccessException)
                {
                    // Analysis output is already loaded; cleanup is best effort.
                }
            }
        }

        private static string? FindRunnerPath()
        {
            string outputPath = Path.Combine(
                AppContext.BaseDirectory,
                "Tools",
                "GuitarAi",
                "guitar_ai_transcribe.py");

            if (File.Exists(outputPath))
            {
                return outputPath;
            }

            string sourcePath = Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                "..",
                "Tools",
                "GuitarAi",
                "guitar_ai_transcribe.py");

            return File.Exists(sourcePath)
                ? Path.GetFullPath(sourcePath)
                : null;
        }

        private static IEnumerable<PythonCommand> GetPythonCommands()
        {
            string managedRuntime = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "TabTrainer",
                "AiRuntime",
                "Scripts",
                "python.exe");

            if (File.Exists(managedRuntime))
            {
                yield return new PythonCommand(
                    managedRuntime,
                    Array.Empty<string>());
            }

            yield return new PythonCommand("python", Array.Empty<string>());
            yield return new PythonCommand("python3", Array.Empty<string>());
            yield return new PythonCommand("py", new[] { "-3" });
        }

        private static async Task<ProcessResult> RunProcessAsync(
            PythonCommand command,
            string runnerPath,
            IEnumerable<string> arguments,
            CancellationToken cancellationToken,
            Action<ModelProcessProgress>? progressCallback = null)
        {
            ProcessStartInfo startInfo = new()
            {
                FileName = command.Executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (string prefixArgument in command.PrefixArguments)
            {
                startInfo.ArgumentList.Add(prefixArgument);
            }

            startInfo.ArgumentList.Add(runnerPath);

            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            try
            {
                using Process process = new()
                {
                    StartInfo = startInfo
                };

                if (!process.Start())
                {
                    return new ProcessResult(-1, string.Empty, string.Empty);
                }

                Task<string> standardOutput = ReadStandardOutputAsync(
                    process,
                    progressCallback,
                    cancellationToken);

                Task<string> standardError =
                    process.StandardError.ReadToEndAsync(cancellationToken);

                try
                {
                    await process.WaitForExitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }

                    throw;
                }

                return new ProcessResult(
                    process.ExitCode,
                    await standardOutput,
                    await standardError);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return new ProcessResult(-1, string.Empty, string.Empty);
            }
        }

        private static async Task<string> ReadStandardOutputAsync(
            Process process,
            Action<ModelProcessProgress>? progressCallback,
            CancellationToken cancellationToken)
        {
            StringBuilder output = new();

            while (true)
            {
                string? line = await process.StandardOutput
                    .ReadLineAsync(cancellationToken);

                if (line is null)
                {
                    break;
                }

                output.AppendLine(line);
                if (progressCallback is null ||
                    !TryParseProgress(line, out ModelProgressOutput? parsed) ||
                    parsed is null)
                {
                    continue;
                }

                int processId = parsed.ProcessId ?? process.Id;
                (double cpuTimeSeconds, long workingSetBytes) =
                    ReadProcessMetrics(processId);

                progressCallback(new ModelProcessProgress(
                    Math.Clamp(parsed.Fraction, 0.0, 1.0),
                    string.IsNullOrWhiteSpace(parsed.Stage)
                        ? "AI analysis"
                        : parsed.Stage,
                    parsed.Detail ?? string.Empty,
                    parsed.Completed,
                    parsed.Total,
                    processId,
                    cpuTimeSeconds,
                    workingSetBytes,
                    Math.Max(0.0, parsed.ElapsedSeconds)));
            }

            return output.ToString();
        }

        private static bool TryParseProgress(
            string line,
            out ModelProgressOutput? progress)
        {
            progress = null;
            if (!line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                progress = JsonSerializer.Deserialize<ModelProgressOutput>(
                    line[ProgressPrefix.Length..],
                    JsonOptions);

                return progress is not null;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static (double CpuTimeSeconds, long WorkingSetBytes)
            ReadProcessMetrics(int processId)
        {
            try
            {
                using Process worker = Process.GetProcessById(processId);
                worker.Refresh();
                return (
                    worker.TotalProcessorTime.TotalSeconds,
                    worker.WorkingSet64);
            }
            catch (ArgumentException)
            {
                return (0.0, 0);
            }
            catch (InvalidOperationException)
            {
                return (0.0, 0);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return (0.0, 0);
            }
        }

        private static string TrimDiagnostic(
            string diagnostic)
        {
            string trimmed = (diagnostic ?? string.Empty).Trim();

            return trimmed.Length <= 320
                ? trimmed
                : trimmed[^320..];
        }

        private sealed record PythonCommand(
            string Executable,
            IReadOnlyList<string> PrefixArguments);

        private sealed record ProcessResult(
            int ExitCode,
            string StandardOutput,
            string StandardError);

        private sealed record ModelProcessProgress(
            double Fraction,
            string Stage,
            string Detail,
            int? Completed,
            int? Total,
            int ProcessId,
            double CpuTimeSeconds,
            long WorkingSetBytes,
            double ElapsedSeconds);

        private sealed class ModelProgressOutput
        {
            public double Fraction { get; set; }

            public string? Stage { get; set; }

            public string? Detail { get; set; }

            public int? Completed { get; set; }

            public int? Total { get; set; }

            public int? ProcessId { get; set; }

            public double ElapsedSeconds { get; set; }
        }

        private sealed class ModelOutput
        {
            public string? Engine { get; set; }

            public string? GuitarStemFileName { get; set; }

            public List<ModelNote> Notes { get; set; } = new();
        }

        private sealed class ModelNote
        {
            public double StartTimeSeconds { get; set; }

            public double DurationSeconds { get; set; }

            public int MidiNote { get; set; }

            public double Confidence { get; set; }

            public double DetectionEvidence { get; set; }

            public double OnsetEvidence { get; set; }

            public double DurationEvidence { get; set; }

            public double PassSupport { get; set; }

            public double SourceAgreement { get; set; }

            public double GuitarModelEvidence { get; set; }

            public List<double>? PitchBendSemitones { get; set; }

            public int? StringNumber { get; set; }

            public int? Fret { get; set; }
        }
    }

    internal sealed record GuitarModelAvailability(
        bool IsAvailable,
        string Message);

    internal sealed record GuitarModelProgressSmokeReport(
        bool Passed,
        int EventCount,
        string Message);

    internal sealed record GuitarModelNote(
        int MidiNote,
        double StartTimeSeconds,
        double DurationSeconds,
        double Confidence,
        double DetectionEvidence,
        double OnsetEvidence,
        double DurationEvidence,
        double PassSupport,
        double SourceAgreement,
        double GuitarModelEvidence,
        double MaximumPitchOffsetCents,
        double MinimumPitchOffsetCents,
        int? SuggestedStringNumber,
        int? SuggestedFret);

    internal sealed record GuitarModelTranscriptionResult(
        bool Succeeded,
        string EngineName,
        string Warning,
        IReadOnlyList<GuitarModelNote> Notes,
        byte[]? GuitarStemWave)
    {
        public static GuitarModelTranscriptionResult Unavailable(
            string warning)
        {
            return new GuitarModelTranscriptionResult(
                false,
                string.Empty,
                warning,
                Array.Empty<GuitarModelNote>(),
                null);
        }
    }
}
