namespace AiDevHelpers.Helpers.CodeWorkHelper;

public sealed record CodeWorkOptions
{
    public double ConfidenceThreshold { get; init; } = 0.65;
    public double ModelCallThreshold { get; init; } = 0.55;
    public int MaxPlanSteps { get; init; } = 30;
    public bool RequireAnchorMatch { get; init; } = true;
    public string BackupPath { get; init; } = ".aidevhelpers/backups";
}
