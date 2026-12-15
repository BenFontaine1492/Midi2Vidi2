namespace Midi2Vidi.Video;

/// <summary>
/// Lets a note sound longer than its recording, like the sustain loop of a sampler: a steady stretch at the end of the
/// sounding part of the recording is repeated for as long as the note is held.
/// The loop start is chosen so the waveform before it matches the waveform before the loop end (whole pitch periods),
/// and the last <see cref="CrossfadeSeconds"/> of the loop are blended into the audio before its start, so jumping back
/// neither clicks nor changes the tone.
/// </summary>
internal sealed class SustainLoop
{
    /// <summary>Length of the windows the loudness is measured in.</summary>
    private const double AnalysisWindowSeconds = 0.01;

    /// <summary>The sounding part ends with the last window at least this loud (relative to the loudest window).</summary>
    private const double SoundingThreshold = 0.3;

    private const double TargetLoopSeconds = 0.5;
    private const double MinimumLoopSeconds = 0.12;
    private const double CrossfadeSeconds = 0.06;

    /// <summary>How far the loop start is moved to find the best match: the longest pitch period covered (40 Hz).</summary>
    private const double SearchSeconds = 0.025;

    private readonly float[] audio;
    private readonly int channels;
    private readonly int crossfadeFrames;

    /// <summary>The last <see cref="crossfadeFrames"/> frames of the loop, blended into the frames before its start.</summary>
    private readonly float[] blendedEnd;

    private SustainLoop(float[] audio, int channels, long start, long end, int crossfadeFrames)
    {
        this.audio = audio;
        this.channels = channels;
        this.crossfadeFrames = crossfadeFrames;
        Start = start;
        End = end;

        var length = end - start;
        blendedEnd = new float[crossfadeFrames * channels];
        for (var index = 0; index < crossfadeFrames; index++)
        {
            var frame = end - crossfadeFrames + index;
            var toStart = (index + 0.5f) / crossfadeFrames;
            for (var channel = 0; channel < channels; channel++)
            {
                blendedEnd[index * channels + channel] =
                    audio[frame * channels + channel] * (1 - toStart) + audio[(frame - length) * channels + channel] * toStart;
            }
        }
    }

    /// <summary>First frame of the repeated part.</summary>
    public long Start { get; }

    /// <summary>Frame after the repeated part: the end of the sounding part of the recording.</summary>
    public long End { get; }

    public long Length => End - Start;

    /// <summary>
    /// Finds the loop of one recording (interleaved float PCM), or null if it has no steady part long enough to loop
    /// (silent, or too short after its attack).
    /// </summary>
    public static SustainLoop? Find(float[] audio, int channels, int sampleRate)
    {
        var frames = audio.Length / channels;
        var mono = new float[frames];
        for (var frame = 0; frame < frames; frame++)
        {
            var sum = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                sum += audio[frame * channels + channel];
            }

            mono[frame] = sum / channels;
        }

        // Loudness per window: the loop goes after the loudest window (the attack) and ends where the sound fades.
        var windowFrames = Math.Max(1, (int)Math.Round(AnalysisWindowSeconds * sampleRate));
        var windowCount = frames / windowFrames;
        if (windowCount == 0)
        {
            return null;
        }

        var loudness = new double[windowCount];
        for (var window = 0; window < windowCount; window++)
        {
            double sum = 0;
            for (var frame = window * windowFrames; frame < (window + 1) * windowFrames; frame++)
            {
                sum += mono[frame] * mono[frame];
            }

            loudness[window] = Math.Sqrt(sum / windowFrames);
        }

        var loudest = 0;
        for (var window = 1; window < windowCount; window++)
        {
            if (loudness[window] > loudness[loudest])
            {
                loudest = window;
            }
        }

        if (loudness[loudest] < 1e-4)
        {
            return null;
        }

        var lastSounding = windowCount - 1;
        while (loudness[lastSounding] < SoundingThreshold * loudness[loudest])
        {
            lastSounding--;
        }

        long end = (lastSounding + 1) * windowFrames;
        var crossfadeFrames = (int)Math.Round(CrossfadeSeconds * sampleRate);
        var searchFrames = (int)Math.Round(SearchSeconds * sampleRate);
        var minimumLength = (int)Math.Round(MinimumLoopSeconds * sampleRate);

        // The loop start stays after the attack and leaves room for the crossfade before it.
        long earliestStart = Math.Max((loudest + 1) * windowFrames, crossfadeFrames);
        var targetLength = Math.Min((long)Math.Round(TargetLoopSeconds * sampleRate), (end - earliestStart) / 2);
        if (targetLength < minimumLength)
        {
            return null;
        }

        var firstCandidate = Math.Max(earliestStart, end - targetLength - searchFrames);
        var lastCandidate = Math.Min(end - minimumLength, end - targetLength + searchFrames);
        var bestStart = end - targetLength;
        var bestMatch = double.NegativeInfinity;
        for (var candidate = firstCandidate; candidate <= lastCandidate; candidate++)
        {
            var match = Similarity(mono, end - crossfadeFrames, candidate - crossfadeFrames, crossfadeFrames);
            if (match > bestMatch)
            {
                bestMatch = match;
                bestStart = candidate;
            }
        }

        return new SustainLoop(audio, channels, bestStart, end, crossfadeFrames);
    }

    /// <summary>
    /// One sample of the looped sound, <paramref name="offset"/> frames after the note start: the recording up to the
    /// loop, then the loop over and over.
    /// </summary>
    public float Read(long offset, int channel)
    {
        var crossfadeStart = End - crossfadeFrames;
        if (offset < crossfadeStart)
        {
            return audio[offset * channels + channel];
        }

        var position = offset < End ? offset : Start + (offset - Start) % Length;
        return position >= crossfadeStart
            ? blendedEnd[(position - crossfadeStart) * channels + channel]
            : audio[position * channels + channel];
    }

    /// <summary>Normalized cross-correlation of two stretches of <paramref name="signal"/> (1 = same shape).</summary>
    private static double Similarity(float[] signal, long first, long second, int length)
    {
        double product = 0, firstEnergy = 0, secondEnergy = 0;
        for (var index = 0; index < length; index++)
        {
            double a = signal[first + index], b = signal[second + index];
            product += a * b;
            firstEnergy += a * a;
            secondEnergy += b * b;
        }

        var energy = Math.Sqrt(firstEnergy * secondEnergy);
        return energy > 0 ? product / energy : 0;
    }
}
