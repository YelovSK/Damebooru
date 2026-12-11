using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Damebooru.Analyzers;

/// <summary>
/// Reports a <c>Result</c> that is dropped without being looked at, so a failure can't pass silently.
/// Assigning it to <c>_</c> marks the drop as deliberate.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DiscardedResultAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Rule = new(
        id: "DB0001",
        title: "Result is discarded",
        messageFormat: "This {0} is discarded; handle its error, or write '_ = ...' to ignore it on purpose",
        category: "Reliability",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            var resultTypes = new[]
            {
                compilation.GetTypeByMetadataName("Damebooru.Core.Results.Result"),
                compilation.GetTypeByMetadataName("Damebooru.Core.Results.Result`1"),
            };
            if (resultTypes.Any(type => type == null))
            {
                return;
            }

            var awaitableTypes = new[]
            {
                compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1"),
                compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1"),
            };

            bool IsResult(ITypeSymbol? type)
            {
                if (type is not INamedTypeSymbol named)
                {
                    return false;
                }

                if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                    || awaitableTypes.Contains(named.OriginalDefinition, SymbolEqualityComparer.Default))
                {
                    return IsResult(named.TypeArguments[0]);
                }

                return resultTypes.Contains(named.OriginalDefinition, SymbolEqualityComparer.Default);
            }

            start.RegisterOperationAction(operationContext =>
            {
                var value = ((IExpressionStatementOperation)operationContext.Operation).Operation;
                if (value is IAssignmentOperation || !IsResult(value.Type))
                {
                    return;
                }

                operationContext.ReportDiagnostic(Diagnostic.Create(
                    Rule,
                    value.Syntax.GetLocation(),
                    value.Type!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            }, OperationKind.ExpressionStatement);
        });
    }
}
