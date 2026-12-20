using System.Reflection;
using System.Xml.Linq;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Architecture;

/// <summary>
/// Clean Architecture's dependency rule: dependencies point inwards. The domain knows nothing
/// about the other layers or about frameworks, so business rules can be tested and changed
/// without touching the database or the web host.
/// </summary>
/// <remarks>
/// Checked twice: in the project files (the declared dependencies, which catch a wrong
/// reference even before any code uses it) and in the compiled assemblies (what the code
/// actually uses, which only lists references the compiler emitted).
/// </remarks>
public class LayerDependencyTests
{
    private const string Domain = "PaymentOrchestrator.Domain";
    private const string Application = "PaymentOrchestrator.Application";
    private const string Infrastructure = "PaymentOrchestrator.Infrastructure";

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application, Domain)]
    [InlineData(Infrastructure, Application, Domain)]
    public void Layer_project_references_only_inner_layers(string layer, params string[] allowed)
    {
        var projectReferences = LoadProject(layer)
            .Descendants("ProjectReference")
            // Project files use Windows separators; normalize them so this also works on Linux.
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')));

        projectReferences.ShouldBeSubsetOf(allowed);
    }

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application, Domain)]
    [InlineData(Infrastructure, Application, Domain)]
    public void Layer_assembly_references_only_inner_layers(string layer, params string[] allowed)
    {
        var referencedLayers = Assembly.Load(layer)
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith("PaymentOrchestrator.", StringComparison.Ordinal));

        referencedLayers.ShouldBeSubsetOf(allowed);
    }

    // The panel is a client of the API over HTTP, deployed on its own (D-039): none of the API's layers.
    [Fact]
    public void Panel_project_references_no_other_project()
    {
        LoadProject("PaymentOrchestrator.Web").Descendants("ProjectReference").ShouldBeEmpty();
    }

    [Fact]
    public void Domain_project_has_no_package_or_framework_references()
    {
        var project = LoadProject(Domain);

        project.Descendants("PackageReference").ShouldBeEmpty();
        project.Descendants("FrameworkReference").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Dapper")]
    public void Domain_assembly_does_not_reference_frameworks(string framework)
    {
        var references = Assembly.Load(Domain)
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!);

        references.ShouldNotContain(name => name.StartsWith(framework, StringComparison.Ordinal));
    }

    private static XDocument LoadProject(string layer) =>
        XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", layer, $"{layer}.csproj"));

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PaymentOrchestrator.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("PaymentOrchestrator.slnx not found above the test output directory.");
    }
}
