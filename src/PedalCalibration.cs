namespace HePedalCurves;

internal enum CalibrationUpdate
{
    None, RestRecorded, StrokeRecorded, InvalidStroke, Complete
}

internal sealed class PedalCalibration(IEnumerable<AxisMap?> assigned)
{
    public const int RequiredStrokes = 2;

    private const int RestSamples = 8;
    private const int ReturnSamples = 3;

    private readonly HashSet<int> assignedAxes = assigned.OfType<AxisMap>().Select(map => map.Axis).ToHashSet();
    private readonly AxisValues[] restingSamples = new AxisValues[RestSamples];
    private readonly long[] restingNoise = new long[AxisValues.Count];
    private readonly long[] movementThresholds = new long[AxisValues.Count];
    private readonly int[] peaks = new int[AxisValues.Count];
    private AxisValues released;
    private AxisValues previous;
    private int samplesAtRest;
    private int samplesAfterStroke;
    private AxisMap? firstStroke;

    public int CompletedStrokes => Result is not null ? RequiredStrokes : firstStroke is not null ? 1 : 0;
    public AxisMap? Result { get; private set; }

    public CalibrationUpdate Observe(AxisValues axes)
    {
        if (Result is not null) return CalibrationUpdate.None;
        if (samplesAtRest < RestSamples)
        {
            restingSamples[samplesAtRest++] = axes;
            if (samplesAtRest < RestSamples) return CalibrationUpdate.None;
            RecordRest();
            previous = axes;
            return CalibrationUpdate.RestRecorded;
        }

        bool hasStroke = false;
        bool hasReturned = true;
        for (var axis = 0; axis < AxisValues.Count; axis++)
        {
            long movement = (long)axes[axis] - released[axis];
            long priorMovement = (long)previous[axis] - released[axis];
            long travel = Math.Abs((long)peaks[axis] - released[axis]);

            // Two successive samples must support a peak before it can set an endpoint.
            if (Math.Sign(movement) == Math.Sign(priorMovement))
            {
                long sustainedTravel = Math.Min(Math.Abs(movement), Math.Abs(priorMovement));
                if (sustainedTravel >= movementThresholds[axis] && sustainedTravel > travel)
                {
                    peaks[axis] = Math.Abs(movement) < Math.Abs(priorMovement) ? axes[axis] : previous[axis];
                    travel = sustainedTravel;
                }
            }

            if (travel == 0) continue;
            hasStroke = true;
            long releaseTolerance = Math.Max(movementThresholds[axis] / 2, travel / 20);
            hasReturned &= Math.Abs(movement) <= releaseTolerance;
        }
        previous = axes;

        samplesAfterStroke = hasStroke && hasReturned ? samplesAfterStroke + 1 : 0;
        return samplesAfterStroke == ReturnSamples ? FinishStroke() : CalibrationUpdate.None;
    }

    private void RecordRest()
    {
        Span<int> baseline = stackalloc int[AxisValues.Count];
        Span<int> values = stackalloc int[RestSamples];
        for (var axis = 0; axis < AxisValues.Count; axis++)
        {
            for (var sample = 0; sample < RestSamples; sample++)
                values[sample] = restingSamples[sample][axis];
            values.Sort();

            baseline[axis] = (int)(((long)values[RestSamples / 2 - 1] + values[RestSamples / 2]) / 2);
            restingNoise[axis] = (long)values[^2] - values[1];
            movementThresholds[axis] = Math.Max(AxisMap.MinimumTravel, restingNoise[axis] * 4);
            peaks[axis] = baseline[axis];
        }
        released = new AxisValues(baseline);
    }

    private CalibrationUpdate FinishStroke()
    {
        var stroke = AxisMap.Detect(released, new AxisValues(peaks));
        for (var axis = 0; axis < AxisValues.Count; axis++)
            peaks[axis] = released[axis];
        samplesAfterStroke = 0;

        if (stroke is null || assignedAxes.Contains(stroke.Axis))
            return CalibrationUpdate.InvalidStroke;

        if (firstStroke is null)
        {
            firstStroke = stroke;
            return CalibrationUpdate.StrokeRecorded;
        }

        if (stroke.Axis != firstStroke.Axis ||
            (stroke.Pressed > stroke.Released) != (firstStroke.Pressed > firstStroke.Released))
            return CalibrationUpdate.InvalidStroke;

        // Set full input at the smaller of the two repeatable presses.
        long firstTravel = Math.Abs((long)firstStroke.Pressed - firstStroke.Released);
        long secondTravel = Math.Abs((long)stroke.Pressed - stroke.Released);
        var map = firstTravel <= secondTravel ? firstStroke : stroke;
        long travel = Math.Min(firstTravel, secondTravel);
        // Ignore measured rest jitter within 2% of the calibrated range.
        long tolerance = Math.Min(restingNoise[map.Axis], Math.Min(travel / 50, travel - AxisMap.MinimumTravel));
        var direction = Math.Sign((long)map.Pressed - map.Released);
        Result = map with { Released = (int)(map.Released + direction * tolerance) };
        return CalibrationUpdate.Complete;
    }
}
