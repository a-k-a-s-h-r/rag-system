namespace LocalRag.Api;

/// <summary>
/// Where the documents and the saved index are. A relative path in appsettings is read from the repository root
/// (the folder that holds LocalRag.slnx), so the web app and the console app use the same documents and the same index file
/// whatever folder they were started from.
/// </summary>
public sealed record AppPaths(string DocumentsDirectory, string IndexFile)
{
    public static AppPaths From(IConfiguration configuration)
    {
        var root = FindRepositoryRoot();
        return new AppPaths(
            Resolve(root, configuration["LocalRag:DocumentsDirectory"] ?? "documents"),
            Resolve(root, configuration["LocalRag:IndexFile"] ?? "data/index.json"));
    }

    private static string Resolve(string root, string path) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "LocalRag.slnx")))
                {
                    return directory.FullName;
                }
            }
        }
        return Directory.GetCurrentDirectory();
    }
}
