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
    /// <remarks>
    /// Old files are deleted before the new ones are copied. If a file is locked partway through, the folder is left part
    /// emptied, and rerunning recovers it: the manifest is only rewritten once every file is in place.
    /// </remarks>
    public static class GeneratedSourceDirectory
    {
        /// <summary>The manifest of generated files kept in the output folder.</summary>
        public const string ManifestFileName = ".bam-generated";

        /// <summary>The header the C# templates write, used to recognize a generated file in a folder with no manifest.</summary>
        public const string GeneratedHeader = "This file was generated and should not be modified directly";

        // The generator writes <Class>.cs with the header and these companions of it without one (FsDaoTargetStreamResolver,
        // HandlebarsWrapperGenerator).
        private static readonly string[] HeaderlessCompanionSuffixes = { "Collection", "Columns", "Wrapper" };

        private static readonly string[] ProjectExtensions = { ".csproj", ".sln", ".slnx" };

        // Paths match case-insensitively only where the file system does.
        private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        /// <summary>
        /// Replaces the generated files in <paramref name="outputDirectory"/> with those in <paramref name="stagingDirectory"/>.
        /// </summary>
        /// <param name="stagingDirectory">A folder holding only this run's generated files.</param>
        /// <param name="outputDirectory">The output folder; created when missing.</param>
        /// <param name="logger">Told, at Warn, about files left in place that weren't this run's output.</param>
        /// <returns>The files left in place, relative to <paramref name="outputDirectory"/>.</returns>
        /// <exception cref="InvalidOperationException">The output folder fails <see cref="EnsureSafeOutputDirectory"/>.</exception>
        public static IReadOnlyList<string> Replace(string stagingDirectory, string outputDirectory, ILogger? logger = null)
        {
            DirectoryInfo output = new DirectoryInfo(outputDirectory);
            EnsureSafeOutputDirectory(output);
            output.Create();
            string root = Path.TrimEndingDirectorySeparator(output.FullName);

            List<string> generated = Directory.GetFiles(stagingDirectory, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(stagingDirectory, file))
                .Where(relative => !string.Equals(relative, ManifestFileName, PathComparison))
                .ToList();
            HashSet<string> written = new HashSet<string>(generated.Select(Normalize), PathComparer);

            bool hasManifest = File.Exists(Path.Combine(root, ManifestFileName));
            HashSet<string> previous = hasManifest ? ReadManifest(root) : RecognizeGenerated(root);
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = Normalize(Path.GetRelativePath(root, file));
                if (string.Equals(relative, ManifestFileName, PathComparison))
                {
                    continue;
                }

                if (written.Contains(relative) || previous.Contains(relative))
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

            RemoveEmptySubdirectories(root);
            File.WriteAllLines(Path.Combine(root, ManifestFileName), written.OrderBy(name => name, StringComparer.Ordinal));

            List<string> leftInPlace = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(file => Normalize(Path.GetRelativePath(root, file)))
                .Where(relative => !written.Contains(relative) && !string.Equals(relative, ManifestFileName, PathComparison))
                .OrderBy(relative => relative, StringComparer.Ordinal)
                .ToList();
            if (leftInPlace.Count > 0)
            {
                logger?.Warning("Left {0} file(s) in {1} that this run didn't generate: {2}", leftInPlace.Count, root, string.Join(", ", leftInPlace));
            }

            return leftInPlace;
        }

        /// <summary>
        /// Refuses an output folder it isn't safe to delete generated files from:
        /// <list type="bullet">
        /// <item>a folder that is, or holds anywhere below it, a link (symlink or junction): deletion would follow it out of
        /// the folder;</item>
        /// <item>one that holds, anywhere below it, a project, a solution or a <c>.git</c> folder or file: it isn't a
        /// generated-source folder, and header-based recognition would reach into the projects;</item>
        /// <item>one that holds another output folder's manifest below it.</item>
        /// </list>
        /// A folder that doesn't exist yet passes.
        /// </summary>
        public static void EnsureSafeOutputDirectory(DirectoryInfo output)
        {
            output.Refresh();
            if (!output.Exists)
            {
                return;
            }

            if (IsLink(output))
            {
                throw new InvalidOperationException($"{output.FullName} is a link. Point WriteSourceTo at a real folder of its own, such as Generated_Dao.");
            }

            Walk(output, true);
        }

        private static void Walk(DirectoryInfo directory, bool isRoot)
        {
            EnumerationOptions options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = false };
            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos("*", options))
            {
                if (IsLink(entry))
                {
                    throw new InvalidOperationException($"{entry.FullName} is a link inside a generated-source folder, so regenerating could delete or write files outside it. Remove the link.");
                }

                if (string.Equals(entry.Name, ".git", StringComparison.OrdinalIgnoreCase)
                    || (entry is FileInfo && ProjectExtensions.Any(extension => entry.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))))
                {
                    throw new InvalidOperationException($"{entry.FullName} is a project, solution or repository inside the output folder, so it can't be a generated-source folder. Point WriteSourceTo at a folder of its own, such as Generated_Dao.");
                }

                if (!isRoot && entry is FileInfo && string.Equals(entry.Name, ManifestFileName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"{entry.FullName} belongs to another generated-source folder inside this one. Point WriteSourceTo at a folder of its own.");
                }

                if (entry is DirectoryInfo child)
                {
                    Walk(child, false);
                }
            }
        }

        private static bool IsLink(FileSystemInfo entry)
        {
            return (entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget != null;
        }

        // Only files found under the output folder are ever deleted (Replace enumerates the folder and looks each one up
        // here), so an entry naming a path outside it, rooted or climbing out with "..", matches nothing.
        private static HashSet<string> ReadManifest(string root)
        {
            HashSet<string> entries = new HashSet<string>(PathComparer);
            foreach (string line in File.ReadAllLines(Path.Combine(root, ManifestFileName)))
            {
                string entry = line.Trim();
                if (entry.Length > 0)
                {
                    entries.Add(Normalize(entry));
                }
            }

            return entries;
        }

        // With no manifest (a folder an older generator wrote), a .cs file is generated when it carries the header, or when
        // it is a header-less companion (<Class>Collection.cs, <Class>Columns.cs, <Class>Wrapper.cs) of a <Class>.cs in the
        // same folder that does.
        private static HashSet<string> RecognizeGenerated(string root)
        {
            List<string> files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Select(file => Normalize(Path.GetRelativePath(root, file)))
                .ToList();
            HashSet<string> withHeader = new HashSet<string>(files.Where(relative => CarriesGeneratedHeader(Path.Combine(root, relative))), PathComparer);
            HashSet<string> recognized = new HashSet<string>(withHeader, PathComparer);
            foreach (string relative in files)
            {
                foreach (string suffix in HeaderlessCompanionSuffixes)
                {
                    string companionEnding = suffix + ".cs";
                    if (relative.EndsWith(companionEnding, PathComparison) && relative.Length > companionEnding.Length
                        && withHeader.Contains(relative.Substring(0, relative.Length - companionEnding.Length) + ".cs"))
                    {
                        recognized.Add(relative);
                    }
                }
            }

            return recognized;
        }

        private static bool CarriesGeneratedHeader(string file)
        {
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

        private static void RemoveEmptySubdirectories(string root)
        {
            foreach (string directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
        }

        private static string Normalize(string relative)
        {
            return relative.Replace('\\', '/');
        }
    }
}
