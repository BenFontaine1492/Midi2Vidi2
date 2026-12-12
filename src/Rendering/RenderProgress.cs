namespace Midi2Vidi.Rendering;

/// <summary>How far a render is: 0..1 overall, the step it is working on, and how far each planned step is.</summary>
public sealed record RenderProgressSnapshot(double Fraction, string Stage, IReadOnlyList<RenderStepSnapshot> Steps);

/// <summary>One planned step of a render and how far it is (0..1).</summary>
public sealed record RenderStepSnapshot(string Label, double Fraction);

/// <summary>
/// Tracks the progress of one render for a progress bar. The pipeline plans its steps up front, each with a weight
/// (a rough guess of how long it takes compared to the others), then begins them one by one and reports how far
/// each one is. Thread-safe: steps may report from parallel workers.
/// </summary>
public sealed class RenderProgress
{
    private readonly object gate = new();
    private readonly List<Step> steps = new();
    private string stage = "Preparing";
    private bool finished;

    public Step AddStep(string label, double weight)
    {
        var step = new Step(this, label, weight);
        lock (gate)
        {
            steps.Add(step);
        }

        return step;
    }

    /// <summary>Sets the text shown above the bar, for work that runs several steps at once.</summary>
    public void SetStage(string text)
    {
        lock (gate)
        {
            stage = text;
        }
    }

    /// <summary>Marks the whole render as done (100 %).</summary>
    public void Finish()
    {
        lock (gate)
        {
            finished = true;
            stage = "Done";
        }
    }

    public RenderProgressSnapshot Snapshot()
    {
        lock (gate)
        {
            var stepSnapshots = steps
                .Select(step => new RenderStepSnapshot(step.Label, finished ? 1 : step.Fraction))
                .ToList();
            if (finished)
            {
                return new RenderProgressSnapshot(1, stage, stepSnapshots);
            }

            var totalWeight = steps.Sum(step => step.Weight);
            var fraction = totalWeight > 0 ? steps.Sum(step => step.Weight * step.Fraction) / totalWeight : 0;
            return new RenderProgressSnapshot(Math.Clamp(fraction, 0, 1), stage, stepSnapshots);
        }
    }

    public sealed class Step
    {
        private readonly RenderProgress owner;

        internal Step(RenderProgress owner, string label, double weight)
        {
            this.owner = owner;
            Label = label;
            Weight = Math.Max(0, weight);
        }

        public string Label { get; }

        public double Weight { get; }

        internal double Fraction { get; private set; }

        public void Begin()
        {
            lock (owner.gate)
            {
                owner.stage = Label;
            }
        }

        /// <summary>Reports how far this step is (0..1). The bar never moves backwards.</summary>
        public void Report(double fraction)
        {
            if (double.IsNaN(fraction))
            {
                return;
            }

            lock (owner.gate)
            {
                Fraction = Math.Max(Fraction, Math.Clamp(fraction, 0, 1));
            }
        }

        public void Complete() => Report(1);
    }
}
