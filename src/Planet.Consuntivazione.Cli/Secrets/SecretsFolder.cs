namespace Planet.Consuntivazione.Secrets;

/// <summary>The git-ignored <c>secrets/</c> folder holding per-service configuration and token caches.</summary>
public static class SecretsFolder
{
    private const string FolderName = "secrets";

    /// <summary>
    /// Full path of the <c>secrets</c> folder, looked for in the current directory and then
    /// each parent, so it works from the repo root or a build output folder.
    /// </summary>
    public static string Locate()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, FolderName);
            if (Directory.Exists(candidate))
                return candidate;
        }
        throw new DirectoryNotFoundException($"No \"{FolderName}\" folder in the current directory or any parent.");
    }

    /// <summary>Full path of a file inside the secrets folder; throws if it does not exist.</summary>
    public static string LocateFile(string fileName)
    {
        var path = Path.Combine(Locate(), fileName);
        return File.Exists(path) ? path : throw new FileNotFoundException($"{FolderName}/{fileName} not found.", path);
    }
}
