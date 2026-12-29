using Microsoft.Extensions.DependencyInjection;
using VL.Model;
using Session = VL.HDE.ViewModel.Session;

namespace VL.PowerUps.Summon;

/// <param name="IsInstalled">Otherwise vvvv only knows that it exists, and gets it from the internet.</param>
sealed record Library(string Id, bool IsInstalled, string About);

/// <summary>The libraries a document could use. vvvv's list has the installed ones, and those it knows from nuget.org.</summary>
static class Libraries
{
    static Session? Current => VLSession.Instance?.Services.GetService<Session>();

    /// <summary>Those the document doesn't use yet.</summary>
    public static List<Library> Missing(Document document)
    {
        if (Current is not { } session || document.FilePath is not { Length: > 0 }) return [];
        var used = document.Dependencies.OfType<NugetDependency>().Select(d => d.PackageId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return session.VLPackages.Where(p => !p.IsDeprecated && !p.IsExtension && p.Version != null && !used.Contains(p.Id)).DistinctBy(p => p.Id)
            .Select(p => new Library(p.Id, p.IsInstalled, (p.Summary.Length > 0 ? p.Summary : p.Description).ReplaceLineEndings(" ").Trim())).ToList();
    }

    /// <summary>Changes when one gets installed.</summary>
    public static int InstalledCount
    {
        get
        {
            var count = 0;
            foreach (var package in Current?.VLPackages ?? [])
                if (package.IsInstalled) count++;
            return count;
        }
    }

    /// <summary>It is in use already in another version, or can't be exchanged while vvvv runs.</summary>
    public static bool NeedsRestart => Current?.RestartRequired == true;

    public static async Task Add(Document document, string library)
    {
        var session = Current ?? throw new InvalidOperationException("vvvv doesn't tell which libraries there are");
        var package = session.VLPackages.First(p => p.Id == library);
        await VLSession.Instance!.AddOrUpdatePackageReferenceAsync(document.FilePath, library, package.Version);
    }
}
