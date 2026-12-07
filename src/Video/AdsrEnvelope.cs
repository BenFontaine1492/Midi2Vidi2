using System.Globalization;

namespace Midi2Vidi.Video;

/// <summary>
/// Volume shape of every note: fade in over <see cref="AttackSeconds"/>, fall to <see cref="SustainLevel"/> over
/// <see cref="DecaySeconds"/>, hold while the note is played, then fade out over <see cref="ReleaseSeconds"/> after
/// the note ends. The release lets the recording ring on under the following notes instead of stopping abruptly.
/// </summary>
public sealed record AdsrEnvelope(double AttackSeconds, double DecaySeconds, double SustainLevel, double ReleaseSeconds)
{
    /// <summary>Shortest fade at the start and end of a sound, so cuts never click.</summary>
    public const double MinimumFadeSeconds = 0.005;

    /// <summary>No shaping: full volume for the length of the note (the classic, clip-by-clip sound).</summary>
    public static readonly AdsrEnvelope None = new(0, 0, 1, 0);

    /// <summary>True when the envelope sounds the same as <see cref="None"/>.</summary>
    public bool IsNeutral =>
        AttackSeconds <= MinimumFadeSeconds && ReleaseSeconds <= MinimumFadeSeconds && (SustainLevel >= 1 || DecaySeconds <= 0);

    public AdsrEnvelope Validated()
    {
        if (AttackSeconds < 0 || DecaySeconds < 0 || ReleaseSeconds < 0)
        {
            throw new ArgumentException("Attack, decay and release must not be negative.");
        }

        if (SustainLevel is < 0 or > 1)
        {
            throw new ArgumentException($"Sustain must be between 0 and 1 (got {SustainLevel}).");
        }

        return this;
    }

    /// <summary>Volume (0..1) at <paramref name="seconds"/> after the note started, while the note is still held.</summary>
    public double HeldLevel(double seconds)
    {
        var attack = Math.Max(AttackSeconds, MinimumFadeSeconds);
        if (seconds < attack)
        {
            return Math.Max(0, seconds) / attack;
        }

        seconds -= attack;
        if (seconds < DecaySeconds)
        {
            return 1 - (1 - SustainLevel) * seconds / DecaySeconds;
        }

        return SustainLevel;
    }

    /// <summary>Length of the fade after the note ends.</summary>
    public double EffectiveReleaseSeconds => Math.Max(ReleaseSeconds, MinimumFadeSeconds);

    /// <summary>Parses "attack,decay,sustain,release", e.g. "0.01,0.1,0.8,0.3" (seconds, level 0..1, seconds).</summary>
    public static AdsrEnvelope Parse(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4 || !parts.All(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
        {
            throw new ArgumentException($"An envelope is written as attack,decay,sustain,release, e.g. 0.01,0.1,0.8,0.3 (got '{text}').");
        }

        var values = parts.Select(part => double.Parse(part, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        return new AdsrEnvelope(values[0], values[1], values[2], values[3]).Validated();
    }

    public override string ToString() =>
        $"attack {AttackSeconds * 1000:0.#} ms, decay {DecaySeconds * 1000:0.#} ms, "
        + $"sustain {SustainLevel * 100:0.#}%, release {ReleaseSeconds * 1000:0.#} ms";
}
