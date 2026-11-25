using System.Xml.Linq;

namespace CTE.FileOrganizer.UnitTests;

public sealed class DependencyBoundaryTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void Core_does_not_reference_other_project_layers_or_wpf()
    {
        var names = typeof(CTE.FileOrganizer.Core.Class1).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.DoesNotContain(names, n => n is not null && (n.StartsWith("CTE.FileOrganizer.", StringComparison.Ordinal) || n is "PresentationCore" or "PresentationFramework" or "WindowsBase"));
    }

    [Fact]
    public void Application_does_not_reference_infrastructure_or_wpf()
    {
        var names = typeof(CTE.FileOrganizer.Application.Class1).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.DoesNotContain(names, n => n is "CTE.FileOrganizer.Infrastructure" or "CTE.FileOrganizer.App" or "PresentationCore" or "PresentationFramework" or "WindowsBase");
    }

    [Fact]
    public void Core_project_has_no_project_references() =>
        Assert.Empty(ProjectReferences("src/CTE.FileOrganizer.Core/CTE.FileOrganizer.Core.csproj"));

    [Fact]
    public void Application_project_references_only_core() =>
        Assert.Equal(new[] { "CTE.FileOrganizer.Core.csproj" },
            ProjectReferences("src/CTE.FileOrganizer.Application/CTE.FileOrganizer.Application.csproj"));

    [Fact]
    public void Infrastructure_project_references_only_core_and_application() =>
        Assert.Equal(new[] { "CTE.FileOrganizer.Application.csproj", "CTE.FileOrganizer.Core.csproj" },
            ProjectReferences("src/CTE.FileOrganizer.Infrastructure/CTE.FileOrganizer.Infrastructure.csproj")
                .OrderBy(value => value, StringComparer.Ordinal));

    [Fact]
    public void App_project_references_only_composition_layers_and_no_packages()
    {
        var path = Path.Combine(RepositoryRoot, "src/CTE.FileOrganizer.App/CTE.FileOrganizer.App.csproj");
        Assert.Equal(new[]
            {
                "CTE.FileOrganizer.Application.csproj", "CTE.FileOrganizer.Core.csproj",
                "CTE.FileOrganizer.Infrastructure.csproj"
            },
            ProjectReferences(path).OrderBy(value => value, StringComparer.Ordinal));
        var packages = XDocument.Load(path).Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(value => value is not null)
            .ToArray();
        Assert.Empty(packages);
    }

    [Fact]
    public void No_project_other_than_app_references_app()
    {
        var projects = Directory.EnumerateFiles(Path.Combine(RepositoryRoot, "src"), "*.csproj",
                SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(RepositoryRoot, "tests"), "*.csproj",
                SearchOption.AllDirectories))
            .Where(path => !path.EndsWith("CTE.FileOrganizer.App.csproj", StringComparison.OrdinalIgnoreCase));
        var offenders = projects.Where(path => ProjectReferences(path)
            .Contains("CTE.FileOrganizer.App.csproj", StringComparer.OrdinalIgnoreCase)).ToArray();
        Assert.Empty(offenders);
    }

    private static string[] ProjectReferences(string relativePath)
    {
        var path = Path.Combine(RepositoryRoot, relativePath);
        Assert.True(File.Exists(path), $"Project file not found: {path}");
        return XDocument.Load(path).Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(value => value is not null)
            .Select(value => Path.GetFileName(value!.Replace('\\', '/')))
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "CTE.FileOrganizer.sln")))
            directory = directory.Parent;
        return directory?.FullName ??
               throw new InvalidOperationException("The repository root could not be located.");
    }
}
