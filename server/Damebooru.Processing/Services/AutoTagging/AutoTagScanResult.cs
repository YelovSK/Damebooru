using Damebooru.Core.Entities;

namespace Damebooru.Processing.Services.AutoTagging;

public sealed record AutoTagScanResult(
    AutoTagScanStatus Status,
    bool ShouldApply,
    AutoTagExecutionDirective? Directive);
