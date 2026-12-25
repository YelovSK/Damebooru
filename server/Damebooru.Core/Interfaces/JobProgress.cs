namespace Damebooru.Core.Interfaces;

/// <summary>
/// What a running job is doing; missing numbers mean indeterminate.
/// </summary>
public sealed record JobProgress(string Activity, int? Current = null, int? Total = null);
