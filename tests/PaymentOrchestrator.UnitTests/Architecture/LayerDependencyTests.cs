using System.Reflection;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Architecture;

/// <summary>
/// Clean Architecture's dependency rule: dependencies point inwards. The domain knows nothing
/// about the other layers or about frameworks, so business rules can be tested and changed
/// without touching the database or the web host.
/// </summary>
public class LayerDependencyTests
{
    private const string Domain = "PaymentOrchestrator.Domain";
    private const string Application = "PaymentOrchestrator.Application";
    private const string Infrastructure = "PaymentOrchestrator.Infrastructure";

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application, Domain)]
    [InlineData(Infrastructure, Application, Domain)]
    public void Layer_references_only_inner_layers(string layer, params string[] allowed)
    {
        var referencedLayers = Assembly.Load(layer)
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith("PaymentOrchestrator.", StringComparison.Ordinal));

        referencedLayers.ShouldBeSubsetOf(allowed);
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Dapper")]
    public void Domain_does_not_reference_frameworks(string framework)
    {
        var references = Assembly.Load(Domain)
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!);

        references.ShouldNotContain(name => name.StartsWith(framework, StringComparison.Ordinal));
    }
}
