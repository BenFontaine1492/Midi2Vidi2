using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Midi2Vidi.Midi;

namespace Midi2Vidi.Video;

/// <summary>One line of a detected timestamps file. A missing note has no start time.</summary>
public sealed record DetectedNote(double? StartSeconds, int Pitch, string? Remark)
{
    public bool IsMissing => StartSeconds is null;
}

public sealed record NoteDetectionResult(IReadOnlyList<DetectedNote> Notes, IReadOnlyList<string> Warnings)
{
    /// <summary>MIDI number of the first recorded note.</summary>
    public int? BasePitch => Notes.Count > 0 ? Notes[0].Pitch : null;

    public int MissingCount => Notes.Count(note => note.IsMissing);

    public int FoundCount => Notes.Count - MissingCount;

    /// <summary>Timestamps file content: one start time per line, with the note name (and hints) as # comments.</summary>
    public string ToTimestampsText(string source)
    {
        var text = new StringBuilder();
        if (Notes.Count == 0)
        {
            return $"# No notes detected in {source}.\n";
        }

        text.Append($"# Detected from {source}: {FoundCount} note(s), "
            + $"{NoteNames.ToName(Notes[0].Pitch)}..{NoteNames.ToName(Notes[^1].Pitch)}\n");
        if (MissingCount > 0)
        {
            text.Append($"# {MissingCount} note(s) could not be found: replace each MISSING line with the start time of that note.\n");
        }

        foreach (var note in Notes)
        {
            var name = NoteNames.ToName(note.Pitch);
            if (note.StartSeconds is double start)
            {
                text.Append(start.ToString("0.000", CultureInfo.InvariantCulture)).Append("  # ").Append(name);
                if (note.Remark is not null)
                {
                    text.Append("  (check: ").Append(note.Remark).Append(')');
                }

                text.Append('\n');
            }
            else
            {
                text.Append("# MISSING ").Append(name).Append(": put its start time here\n");
            }
        }

        return text.ToString();
    }
}

/// <summary>
/// Finds the start of every note in a recording of an instrument played one note at a time, going up a semitone
/// per note. Onsets are found with spectral flux, pitches with YIN, and the expected semitone steps are used to
/// fix octave errors, drop repeated or stray sounds and look again (more sensitively) where a note is missing.
/// </summary>
public static class NoteDetector
{
    private const int SampleRate = 22_050;
    private const int FrameSize = 1024;
    private const int Hop = 256;
    private const int YinWindow = 1024;

    /// <summary>Lowest pitch looked for: below A0 (27.5 Hz), the lowest note of a piano.</summary>
    private const double MinFrequency = 25;

    /// <summary>
    /// Highest pitch looked for while no higher note is expected. Searching higher everywhere makes bright tones
    /// read as one of their overtones, so the limit is raised only when the notes walk up there (see <see cref="Pitch"/>).
    /// </summary>
    private const double MaxFrequency = 2000;

    /// <summary>The highest the limit is raised to: above C8 (4186 Hz), the highest note of a piano.</summary>
    private const double MaxExpectedFrequency = 4500;
    private const double MinGapSeconds = 0.1;

    /// <param name="sensitivity">0..1; higher finds quieter notes but also more noise (0.5 = normal).</param>
    public static async Task<NoteDetectionResult> DetectAsync(
        string videoPath, double sensitivity, CancellationToken cancellationToken = default)
    {
        var audio = await ReadMonoAudioAsync(videoPath, cancellationToken);
        return await Task.Run(() => new Analysis(audio, Math.Clamp(sensitivity, 0, 1), cancellationToken).Run(), cancellationToken);
    }

    private static async Task<float[]> ReadMonoAudioAsync(string videoPath, CancellationToken cancellationToken)
    {
        var temporaryPath = Path.Combine(Path.GetTempPath(), $"midi2vidi_detect_{Guid.NewGuid():N}.f32");
        try
        {
            await FFmpeg.RunAsync(new[]
            {
                "-i", videoPath, "-vn", "-ac", "1", "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
                "-f", "f32le", temporaryPath,
            }, cancellationToken);
            var bytes = await File.ReadAllBytesAsync(temporaryPath, cancellationToken);
            return MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, bytes.Length / sizeof(float) * sizeof(float))).ToArray();
        }
        finally
        {
            FFmpeg.TryDelete(temporaryPath);
        }
    }

    private sealed record Onset(int Sample, double Strength);

    private sealed class Analysis
    {
        private readonly float[] audio;
        private readonly double sensitivity;
        private readonly CancellationToken cancellationToken;
        private readonly Dictionary<(int Start, int End, int TauMin), double?> pitchCache = new();
        private readonly int minGapSamples = (int)(MinGapSeconds * SampleRate);

        public Analysis(float[] audio, double sensitivity, CancellationToken cancellationToken)
        {
            this.audio = audio;
            this.sensitivity = sensitivity;
            this.cancellationToken = cancellationToken;
        }

        public NoteDetectionResult Run()
        {
            var candidates = FindOnsetCandidates();

            // Strong onsets are the notes; weaker ones are only used to fill gaps where a note is missing.
            var threshold = 0.45 - 0.35 * sensitivity;
            var main = candidates.Where(onset => onset.Strength >= threshold).ToList();
            var weak = candidates.Where(onset => onset.Strength >= threshold * 0.3).ToList();
            Console.WriteLine($"Note detection: {main.Count} onset(s) found ({weak.Count - main.Count} weaker ones kept for gaps).");

            // Sounds before the first real note (a click, talking) would shift everything: try the first few
            // onsets as start and keep the one that explains the most notes.
            (List<DetectedNote> Notes, int Score, List<string> Warnings)? best = null;
            var bestStart = 0;
            for (var start = 0; start < Math.Min(5, main.Count); start++)
            {
                var attempt = Walk(main, weak, start);
                if (best is null || attempt.Score > best.Value.Score)
                {
                    best = attempt;
                    bestStart = start;
                }
            }

            if (best is null)
            {
                return new NoteDetectionResult(Array.Empty<DetectedNote>(), new[] { "No notes were found. Is the recording silent?" });
            }

            var warnings = new List<string>();
            if (bestStart > 0)
            {
                warnings.Add($"Ignored {bestStart} sound(s) before the first note.");
            }

            warnings.AddRange(best.Value.Warnings);
            return new NoteDetectionResult(best.Value.Notes, warnings);
        }

        /// <summary>Follows the onsets, expecting each note one semitone above the previous one.</summary>
        private (List<DetectedNote> Notes, int Score, List<string> Warnings) Walk(List<Onset> main, List<Onset> weak, int start)
        {
            var notes = new List<DetectedNote>();
            var warnings = new List<string>();
            var score = 0;
            var expected = 0;
            var lastSample = -1;
            var unclearBeforeFirst = new List<Onset>();

            for (var index = start; index < main.Count; index++)
            {
                var onset = main[index];
                var end = index + 1 < main.Count ? main[index + 1].Sample : audio.Length;
                var detected = Pitch(onset.Sample, end, notes.Count > 0 ? expected : null);

                if (notes.Count == 0)
                {
                    if (detected is null)
                    {
                        unclearBeforeFirst.Add(onset);
                        continue;
                    }

                    var firstPitch = Math.Clamp((int)Math.Round(detected.Value), 0, 127);
                    notes.Add(new DetectedNote(Seconds(onset.Sample), firstPitch, null));
                    expected = firstPitch + 1;
                    lastSample = onset.Sample;
                    score++;
                    continue;
                }

                if (expected > 127)
                {
                    warnings.Add($"{Time(onset.Sample)}: sound after the highest possible note, ignored.");
                    continue;
                }

                if (detected is null)
                {
                    // A clear attack without a clear pitch: most likely still the expected note.
                    notes.Add(new DetectedNote(Seconds(onset.Sample), expected, "pitch unclear"));
                    expected++;
                    lastSample = onset.Sample;
                    continue;
                }

                var (pitch, octaveCorrected) = Nearest(detected.Value, expected);
                var difference = pitch - expected;
                if (difference == 0)
                {
                    notes.Add(new DetectedNote(Seconds(onset.Sample), pitch, octaveCorrected ? "octave corrected" : null));
                    expected++;
                    lastSample = onset.Sample;
                    score++;
                }
                else if (difference == -1)
                {
                    warnings.Add($"{Time(onset.Sample)}: {NoteNames.ToName(pitch)} sounded again, ignored.");
                }
                else if (difference is > 0 and <= 6)
                {
                    // Notes are missing: look for weaker attacks in the gap.
                    var gap = weak
                        .Where(candidate => candidate.Sample > lastSample + minGapSamples && candidate.Sample < onset.Sample - minGapSamples)
                        .ToList();
                    for (var gapIndex = 0; gapIndex < gap.Count && expected < pitch; gapIndex++)
                    {
                        var gapEnd = gapIndex + 1 < gap.Count ? gap[gapIndex + 1].Sample : onset.Sample;
                        if (Pitch(gap[gapIndex].Sample, gapEnd, expected) is double gapDetected
                            && Nearest(gapDetected, expected).Pitch == expected)
                        {
                            notes.Add(new DetectedNote(Seconds(gap[gapIndex].Sample), expected, "quiet attack"));
                            expected++;
                            lastSample = gap[gapIndex].Sample;
                            score++;
                        }
                    }

                    while (expected < pitch)
                    {
                        notes.Add(new DetectedNote(null, expected, null));
                        warnings.Add($"{NoteNames.ToName(expected)} not found (before {Time(onset.Sample)}).");
                        expected++;
                        score--;
                    }

                    notes.Add(new DetectedNote(Seconds(onset.Sample), pitch, octaveCorrected ? "octave corrected" : null));
                    expected = pitch + 1;
                    lastSample = onset.Sample;
                    score++;
                }
                else
                {
                    warnings.Add($"{Time(onset.Sample)}: unexpected {NoteNames.ToName(Math.Clamp(pitch, 0, 127))} "
                        + $"(expected {NoteNames.ToName(expected)}), ignored.");
                }
            }

            AddUnclearFirstNotes(notes, unclearBeforeFirst, warnings);
            return (notes, score, warnings);
        }

        /// <summary>
        /// The lowest notes of some instruments (a piano's A0, A#0) have so weak a fundamental that no pitch is heard,
        /// so the walk only starts at the first clear note. Attacks just before it that keep the usual distance
        /// between notes are taken as the semitones below it; anything else before it (a click, talking) is not.
        /// </summary>
        private void AddUnclearFirstNotes(List<DetectedNote> notes, List<Onset> unclearBeforeFirst, List<string> warnings)
        {
            var starts = notes.Where(note => note.StartSeconds is not null).Select(note => note.StartSeconds!.Value).ToList();
            if (unclearBeforeFirst.Count == 0 || starts.Count < 3 || notes[0].StartSeconds is not double next)
            {
                return;
            }

            var gaps = starts.Zip(starts.Skip(1), (a, b) => b - a).Order().ToList();
            var usualGap = gaps[gaps.Count / 2];
            var pitch = notes[0].Pitch;
            var added = new List<DetectedNote>();
            for (var index = unclearBeforeFirst.Count - 1; index >= 0 && pitch > 0; index--)
            {
                var time = Seconds(unclearBeforeFirst[index].Sample);
                if (Math.Abs(next - time - usualGap) > 0.35 * usualGap)
                {
                    break;
                }

                pitch--;
                added.Add(new DetectedNote(time, pitch, "pitch unclear, before the first clear note"));
                next = time;
            }

            if (added.Count > 0)
            {
                added.Reverse();
                notes.InsertRange(0, added);
                warnings.Add($"{added.Count} note(s) before {NoteNames.ToName(pitch + added.Count)} had no clear pitch; "
                    + $"taken as {NoteNames.ToName(pitch)} and up: listen to them.");
            }
        }

        /// <summary>The rounded pitch, or the same pitch class one octave up/down if that is closer to the expected note.</summary>
        private static (int Pitch, bool OctaveCorrected) Nearest(double detected, int expected)
        {
            var rounded = (int)Math.Round(detected);
            var best = new[] { rounded, rounded - 12, rounded + 12 }.MinBy(candidate => Math.Abs(candidate - expected));
            return (best, best != rounded);
        }

        private List<Onset> FindOnsetCandidates()
        {
            var frameCount = (audio.Length - FrameSize) / Hop + 1;
            if (frameCount < 8)
            {
                return new List<Onset>();
            }

            var window = new double[FrameSize];
            for (var i = 0; i < FrameSize; i++)
            {
                window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FrameSize);
            }

            // Spectral flux: how much new energy appears in the (log-compressed) spectrum from frame to frame.
            var bins = FrameSize / 2;
            var previous = new double[bins];
            var current = new double[bins];
            var real = new double[FrameSize];
            var imaginary = new double[FrameSize];
            var flux = new double[frameCount];
            var rms = new double[frameCount];
            for (var frame = 0; frame < frameCount; frame++)
            {
                if (frame % 2048 == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var offset = frame * Hop;
                var sumOfSquares = 0.0;
                for (var i = 0; i < FrameSize; i++)
                {
                    double sample = audio[offset + i];
                    sumOfSquares += sample * sample;
                    real[i] = sample * window[i];
                    imaginary[i] = 0;
                }

                rms[frame] = Math.Sqrt(sumOfSquares / FrameSize);
                Fft(real, imaginary);
                var sum = 0.0;
                for (var bin = 1; bin < bins; bin++)
                {
                    var magnitude = Math.Log(1 + 100 * Math.Sqrt(real[bin] * real[bin] + imaginary[bin] * imaginary[bin]));
                    if (frame > 0 && magnitude > previous[bin])
                    {
                        sum += magnitude - previous[bin];
                    }

                    current[bin] = magnitude;
                }

                flux[frame] = sum;
                (previous, current) = (current, previous);
            }

            var scale = Percentile(flux, 0.99);
            if (scale <= 1e-9)
            {
                return new List<Onset>();
            }

            for (var frame = 0; frame < frameCount; frame++)
            {
                flux[frame] /= scale;
            }

            // Ignore attacks that stay 40 dB below the loudest part of the recording.
            var gate = Percentile(rms, 0.995) * 0.01;

            var candidates = new List<Onset>();
            for (var frame = 1; frame < frameCount; frame++)
            {
                if (flux[frame] < 0.05 || !IsLocalMaximum(flux, frame, 3))
                {
                    continue;
                }

                var loudness = 0.0;
                for (var after = frame; after < Math.Min(frameCount, frame + 12); after++)
                {
                    loudness = Math.Max(loudness, rms[after]);
                }

                if (loudness < gate)
                {
                    continue;
                }

                var strength = flux[frame] - LocalMedian(flux, frame, 25);
                if (strength > 0)
                {
                    candidates.Add(new Onset(RefineOnset(frame), strength));
                }
            }

            // Two attacks closer than the minimum gap are one note: keep the stronger one.
            var merged = new List<Onset>();
            foreach (var onset in candidates.OrderBy(onset => onset.Sample))
            {
                if (merged.Count > 0 && onset.Sample - merged[^1].Sample < minGapSamples)
                {
                    if (onset.Strength > merged[^1].Strength)
                    {
                        merged[^1] = onset;
                    }

                    continue;
                }

                merged.Add(onset);
            }

            return merged;
        }

        /// <summary>
        /// The flux peak only says which analysis frame (~46 ms) contains the attack. The start of the note is where
        /// the waveform rises from the level before it, searched in 1.5 ms blocks.
        /// </summary>
        private int RefineOnset(int frame)
        {
            const int block = 32;
            var center = frame * Hop + FrameSize / 2;
            var from = Math.Max(0, center - FrameSize);
            var to = Math.Min(audio.Length, center + FrameSize / 2);
            var blockCount = (to - from) / block;
            if (blockCount < 4)
            {
                return center;
            }

            var envelope = new double[blockCount];
            for (var index = 0; index < blockCount; index++)
            {
                var peak = 0.0;
                for (var i = from + index * block; i < from + (index + 1) * block; i++)
                {
                    peak = Math.Max(peak, Math.Abs(audio[i]));
                }

                envelope[index] = peak;
            }

            var maximumIndex = 0;
            for (var index = 1; index < blockCount; index++)
            {
                if (envelope[index] > envelope[maximumIndex])
                {
                    maximumIndex = index;
                }
            }

            var baseline = envelope.Take(Math.Max(1, blockCount / 4)).Min();
            var target = baseline + 0.15 * (envelope[maximumIndex] - baseline);
            var start = maximumIndex;
            while (start > 0 && envelope[start - 1] >= target)
            {
                start--;
            }

            return from + start * block;
        }

        /// <summary>Median MIDI pitch (with fraction) of the steady part of a note, or null if it has no clear pitch.</summary>
        /// <param name="expected">The note expected here, if known: a high one raises the highest pitch looked for.</param>
        private double? Pitch(int start, int end, int? expected = null)
        {
            // Up to a few semitones above the expected note, as the walk accepts notes up to 6 semitones higher.
            var ceiling = expected is int note
                ? Math.Clamp(440 * Math.Pow(2, (note + 7 - 69) / 12.0), MaxFrequency, MaxExpectedFrequency)
                : MaxFrequency;
            var tauMax = (int)(SampleRate / MinFrequency);
            var tauMin = Math.Max(2, (int)(SampleRate / ceiling));
            if (pitchCache.TryGetValue((start, end, tauMin), out var cached))
            {
                return cached;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var needed = YinWindow + tauMax + 1;

            // Skip the attack (noisy) and stop before the next note.
            var from = start + (int)(0.05 * SampleRate);
            var to = Math.Min(Math.Min(end - (int)(0.02 * SampleRate), start + (int)(0.6 * SampleRate)), audio.Length);
            if (to - from < needed)
            {
                from = start + (int)(0.015 * SampleRate);
            }

            double? result = null;
            if (to - from >= needed)
            {
                var room = to - from - needed;
                var frames = Math.Clamp(room / 512 + 1, 1, 8);
                var pitches = new List<double>();
                for (var frame = 0; frame < frames; frame++)
                {
                    var position = from + (frames == 1 ? 0 : (int)((long)room * frame / (frames - 1)));
                    if (Yin(position, tauMin, tauMax) is (double midi, double aperiodicity) && aperiodicity < 0.35)
                    {
                        pitches.Add(midi);
                    }
                }

                if (pitches.Count >= Math.Max(1, frames / 3))
                {
                    pitches.Sort();
                    result = pitches[pitches.Count / 2];
                }
            }

            pitchCache[(start, end, tauMin)] = result;
            return result;
        }

        /// <summary>YIN pitch estimate of one window: (MIDI pitch, aperiodicity 0 = clean tone .. 1 = noise).</summary>
        private (double Midi, double Aperiodicity)? Yin(int position, int tauMin, int tauMax)
        {
            var energy = 0.0;
            for (var j = 0; j < YinWindow; j++)
            {
                energy += audio[position + j] * audio[position + j];
            }

            if (energy / YinWindow < 1e-7)
            {
                return null;
            }

            var difference = new double[tauMax + 1];
            for (var tau = 1; tau <= tauMax; tau++)
            {
                var sum = 0.0;
                for (var j = 0; j < YinWindow; j++)
                {
                    var delta = audio[position + j] - audio[position + j + tau];
                    sum += delta * delta;
                }

                difference[tau] = sum;
            }

            // Cumulative mean normalized difference.
            var normalized = new double[tauMax + 1];
            normalized[0] = 1;
            var running = 0.0;
            for (var tau = 1; tau <= tauMax; tau++)
            {
                running += difference[tau];
                normalized[tau] = running > 0 ? difference[tau] * tau / running : 1;
            }

            var chosen = -1;
            for (var tau = tauMin; tau < tauMax; tau++)
            {
                if (normalized[tau] < 0.15)
                {
                    while (tau + 1 < tauMax && normalized[tau + 1] < normalized[tau])
                    {
                        tau++;
                    }

                    chosen = tau;
                    break;
                }
            }

            if (chosen < 0)
            {
                chosen = tauMin;
                for (var tau = tauMin + 1; tau < tauMax; tau++)
                {
                    if (normalized[tau] < normalized[chosen])
                    {
                        chosen = tau;
                    }
                }
            }

            // Parabolic interpolation for a period between whole samples.
            double period = chosen;
            if (chosen > 1 && chosen < tauMax)
            {
                var (left, middle, right) = (normalized[chosen - 1], normalized[chosen], normalized[chosen + 1]);
                var denominator = left - 2 * middle + right;
                if (Math.Abs(denominator) > 1e-12)
                {
                    period = chosen + 0.5 * (left - right) / denominator;
                }
            }

            var frequency = SampleRate / period;
            return (69 + 12 * Math.Log2(frequency / 440), normalized[chosen]);
        }

        private static bool IsLocalMaximum(double[] values, int index, int radius)
        {
            for (var other = Math.Max(0, index - radius); other <= Math.Min(values.Length - 1, index + radius); other++)
            {
                if (values[other] > values[index] || (values[other] == values[index] && other < index))
                {
                    return false;
                }
            }

            return true;
        }

        private static double LocalMedian(double[] values, int index, int radius)
        {
            var from = Math.Max(0, index - radius);
            var to = Math.Min(values.Length - 1, index + radius);
            var window = values[from..(to + 1)];
            Array.Sort(window);
            return window[window.Length / 2];
        }

        private static double Seconds(int sample) => sample / (double)SampleRate;

        private static string Time(int sample) => $"{Seconds(sample):0.00}s";
    }

    private static double Percentile(double[] values, double fraction)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        return sorted[(int)(fraction * (sorted.Length - 1))];
    }

    /// <summary>In-place iterative radix-2 FFT; the length must be a power of two.</summary>
    private static void Fft(double[] real, double[] imaginary)
    {
        var n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }

        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = -2 * Math.PI / length;
            var (stepReal, stepImaginary) = (Math.Cos(angle), Math.Sin(angle));
            for (var i = 0; i < n; i += length)
            {
                var (twiddleReal, twiddleImaginary) = (1.0, 0.0);
                for (var k = 0; k < length / 2; k++)
                {
                    var a = i + k;
                    var b = a + length / 2;
                    var productReal = real[b] * twiddleReal - imaginary[b] * twiddleImaginary;
                    var productImaginary = real[b] * twiddleImaginary + imaginary[b] * twiddleReal;
                    real[b] = real[a] - productReal;
                    imaginary[b] = imaginary[a] - productImaginary;
                    real[a] += productReal;
                    imaginary[a] += productImaginary;
                    (twiddleReal, twiddleImaginary) = (
                        twiddleReal * stepReal - twiddleImaginary * stepImaginary,
                        twiddleReal * stepImaginary + twiddleImaginary * stepReal);
                }
            }
        }
    }
}
