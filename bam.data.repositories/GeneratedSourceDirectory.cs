using Bam.Logging;

namespace Bam.Data.Repositories
{
    /// <summary>
    /// Puts freshly generated source into its output folder in place (bam.data.repositories#53). Each run lists the files it
    /// wrote in a manifest, <see cref="ManifestFileName"/>. The next run deletes only the files that list names, plus any
    /// file the run is about to write, copies the new files in, and leaves everything else in the folder alone. Older code
    /// moved an existing folder to a sibling <c>&lt;name&gt;_1</c>, which stayed inside the project and was compiled next
    /// to the new output.
    /// </summary>
    public static class GeneratedSourceDirectory
    {
        /// <summary>The manifest of generated files kept in the output folder.</summary>
        public const string ManifestFileName = ".bam-generated";

        /// <summary>The header the C# templates write, used to recognize a generated file in a folder with no manifest.</summary>
        public const string GeneratedHeader = "This file was generated and should not be modified directly";

        private static readonly string[] ProjectMarkers = { "*.csproj", "*.sln", "*.slnx" };

        /// <summary>
        /// Replaces the generated files in <paramref name="outputDirectory"/> with those in <paramref name="stagingDirectory"/>.
        /// </summary>
        /// <param name="stagingDirectory">A folder holding only this run's generated files.</param>
        /// <param name="outputDirectory">The output folder; created when missing.</param>
        /// <param name="logger">Told, at Warn, about files left in place that weren't this run's output.</param>
        /// <returns>The files left in place, relative to <paramref name="outputDirectory"/>.</returns>
        /// <exception cref="InvalidOperationException">The output folder is a project, solution or repository root.</exception>
        public static IReadOnlyList<string> Replace(string stagingDirectory, string outputDirectory, ILogger? logger = null)
        {
            DirectoryInfo output = new DirectoryInfo(outputDirectory);
            EnsureNotAProjectRoot(output);
            output.Create();
            string root = Path.TrimEndingDirectorySeparator(output.FullName);

            List<string> generated = Directory.GetFiles(stagingDirectory, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(stagingDirectory, file))
                .Where(relative => !string.Equals(relative, ManifestFileName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            HashSet<string> written = new HashSet<string>(generated.Select(Normalize), StringComparer.OrdinalIgnoreCase);

            HashSet<string> previous = ReadManifest(root);
            bool hasManifest = File.Exists(Path.Combine(root, ManifestFileName));
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = Normalize(Path.GetRelativePath(root, file));
                if (string.Equals(relative, ManifestFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool wasGenerated = hasManifest ? previous.Contains(relative) : CarriesGeneratedHeader(file);
                if (written.Contains(relative) || wasGenerated)
                {
                    File.Delete(file);
                }
            }

            foreach (string relative in generated)
            {
                string target = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(stagingDirectory, relative), target, true);
            }

            File.WriteAllLines(Path.Combine(root, ManifestFileName), written.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));

            List<string> leftInPlace = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(file => Normalize(Path.GetRelativePath(root, file)))
                .Where(relative => !written.Contains(relative) && !string.Equals(relative, ManifestFileName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(relative => relative, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (leftInPlace.Count > 0)
            {
                logger?.Warning("Left {0} file(s) in {1} that this run didn't generate: {2}", leftInPlace.Count, root, string.Join(", ", leftInPlace));
            }

            return leftInPlace;
        }

        /// <summary>
        /// Refuses an output folder that holds a project, a solution or a repository: regenerating there would delete
        /// generated-looking files from a folder that isn't generated output.
        /// </summary>
        public static void EnsureNotAProjectRoot(DirectoryInfo output)
        {
            if (!output.Exists)
            {
                return;
            }

            bool isRoot = ProjectMarkers.Any(pattern => output.GetFiles(pattern).Length > 0)
                || Directory.Exists(Path.Combine(output.FullName, ".git"))
                || File.Exists(Path.Combine(output.FullName, ".git"));
            if (isRoot)
            {
                throw new InvalidOperationException($"{output.FullName} holds a project, solution or repository, so it can't be a generated-source folder. Point WriteSourceTo at a folder of its own, such as Generated_Dao.");
            }
        }

        // Only files found under the output folder are ever deleted (Replace enumerates the folder and looks each one up
        // here), so an entry naming a path outside it, rooted or climbing out with "..", matches nothing.
        private static HashSet<string> ReadManifest(string root)
        {
            string manifest = Path.Combine(root, ManifestFileName);
            HashSet<string> entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(manifest))
            {
                foreach (string line in File.ReadAllLines(manifest))
                {
                    string entry = line.Trim();
                    if (entry.Length > 0)
                    {
                        entries.Add(Normalize(entry));
                    }
                }
            }

            return entries;
        }

        private static bool CarriesGeneratedHeader(string file)
        {
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            using StreamReader reader = new StreamReader(file);
            for (int line = 0; line < 5 && reader.ReadLine() is string text; line++)
            {
                if (text.Contains(GeneratedHeader, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string Normalize(string relative)
        {
            return relative.Replace('\\', '/');
        }
    }
}
