namespace CTE.FileOrganizer.UnitTests;

public sealed class DependencyBoundaryTests
{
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
}
