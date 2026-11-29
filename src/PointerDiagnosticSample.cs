internal struct PointerDiagnosticSample {
    internal double DeltaSeconds;
    internal double RawX, RawY, RawRadius;
    internal double SmoothedX, SmoothedY, SmoothedRadius;
    internal double NormalizedRadius, CurveRatio, SpeedScale;
    internal double AccumulatedXBefore, AccumulatedYBefore;
    internal double AccumulatedXAfter, AccumulatedYAfter;
    internal int Dx, Dy;
    internal string Decision;
}
