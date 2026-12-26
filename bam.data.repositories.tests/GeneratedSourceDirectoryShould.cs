using System.Diagnostics;
using Bam.Data.Repositories.Tests.Regeneration;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#53: regenerating DAO source replaces the generated files in place, leaves anything else in the
    /// output folder alone, and never leaves a "&lt;name&gt;_1" copy inside the project to be compiled.
    /// </summary>
    [UnitTestMenu("Generated source directory should", Selector = "gsd")]
    public class GeneratedSourceDirectoryShould : UnitTestMenuContainer
    {
        private const string Header = "/*\r\n\tThis file was generated and should not be modified directly\r\n*/\r\n";

        public GeneratedSourceDirectoryShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void ReplaceThePreviousRunsFilesInPlaceAndKeepTheRest()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates over a folder holding last run's output and a hand-written file",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    string output = Path.Combine(root.FullName, "Generated_Dao");
                    GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a1"), ("Gone.cs", "gone"), ("Sub/B.cs", "b1")), output);
                    File.WriteAllText(Path.Combine(output, "Notes.cs"), "// mine");

                    IReadOnlyList<string> left = GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a2"), ("Sub/B.cs", "b2")), output);
                    return new ReplaceOutcome(
                        File.ReadAllText(Path.Combine(output, "A.cs")),
                        File.ReadAllText(Path.Combine(output, "Sub", "B.cs")),
                        File.Exists(Path.Combine(output, "Gone.cs")),
                        File.Exists(Path.Combine(output, "Notes.cs")),
                        left,
                        root.GetDirectories().Select(dir => dir.Name).Where(name => name.StartsWith("Generated_Dao", StringComparison.Ordinal)).ToArray());
                })
                .TheTest
                .ShouldPass<ReplaceOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a regenerated file holds the new content", outcome.A == "a2" && outcome.B == "b2");
                    because.ItsTrue("a file last run generated but this run didn't is deleted", !outcome.GoneExists);
                    because.ItsTrue("a file the generator never wrote is kept", outcome.NotesExists);
                    because.ItsTrue($"the kept file is reported ({string.Join(", ", outcome.LeftInPlace)})", outcome.LeftInPlace.SequenceEqual(new[] { "Notes.cs" }));
                    because.ItsTrue($"no sibling copy of the output folder is made ({string.Join(", ", outcome.Siblings)})", outcome.Siblings.SequenceEqual(new[] { "Generated_Dao" }));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RecognizeGeneratedFilesByTheirHeaderWhenThereIsNoManifest()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates over a folder an older generator wrote, which has no manifest",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    DirectoryInfo output = root.CreateSubdirectory("Generated_Dao");
                    File.WriteAllText(Path.Combine(output.FullName, "OldDao.cs"), Header + "class OldDao {}");
                    File.WriteAllText(Path.Combine(output.FullName, "Mine.cs"), "class Mine {}");
                    File.WriteAllText(Path.Combine(output.FullName, "readme.txt"), Header);

                    GeneratedSourceDirectory.Replace(Stage(root, ("NewDao.cs", "new")), output.FullName);
                    return new HeaderOutcome(
                        File.Exists(Path.Combine(output.FullName, "OldDao.cs")),
                        File.Exists(Path.Combine(output.FullName, "Mine.cs")),
                        File.Exists(Path.Combine(output.FullName, "readme.txt")),
                        File.Exists(Path.Combine(output.FullName, "NewDao.cs")),
                        File.ReadAllLines(Path.Combine(output.FullName, GeneratedSourceDirectory.ManifestFileName)));
                })
                .TheTest
                .ShouldPass<HeaderOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a .cs file with the generated header is deleted", !outcome.OldDaoExists);
                    because.ItsTrue("a .cs file without it is kept", outcome.MineExists);
                    because.ItsTrue("a non-.cs file is kept even if it carries the header text", outcome.ReadmeExists);
                    because.ItsTrue("the new file is written", outcome.NewDaoExists);
                    because.ItsTrue($"the manifest lists this run's files ({string.Join(", ", outcome.Manifest)})", outcome.Manifest.SequenceEqual(new[] { "NewDao.cs" }));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void IgnoreManifestEntriesOutsideTheFolder()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates with a manifest naming files outside the output folder",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    DirectoryInfo output = root.CreateSubdirectory("Generated_Dao");
                    string outside = Path.Combine(root.FullName, "Outside.cs");
                    File.WriteAllText(outside, "class Outside {}");
                    string sibling = Path.Combine(root.FullName, "Generated_Dao_x.cs");
                    File.WriteAllText(sibling, "class Sibling {}");
                    File.WriteAllLines(Path.Combine(output.FullName, GeneratedSourceDirectory.ManifestFileName), new[] { "../Outside.cs", outside, "../Generated_Dao_x.cs" });

                    GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a")), output.FullName);
                    return new OutsideOutcome(File.Exists(outside), File.Exists(sibling));
                })
                .TheTest
                .ShouldPass<OutsideOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a relative entry climbing out of the folder deletes nothing", outcome.OutsideExists);
                    because.ItsTrue("an entry whose path only shares the folder's name as a prefix deletes nothing", outcome.SiblingExists);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RefuseAnOutputFolderThatIsAProjectSolutionOrRepository()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates into folders holding a .csproj, a .sln, a .git folder and a .git file",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    bool csproj = Refused(root, "p", dir => File.WriteAllText(Path.Combine(dir, "p.csproj"), "<Project />"));
                    bool sln = Refused(root, "s", dir => File.WriteAllText(Path.Combine(dir, "s.sln"), string.Empty));
                    bool gitDir = Refused(root, "g", dir => Directory.CreateDirectory(Path.Combine(dir, ".git")));
                    bool gitFile = Refused(root, "w", dir => File.WriteAllText(Path.Combine(dir, ".git"), "gitdir: elsewhere"));
                    bool plain = Refused(root, "plain", _ => { });
                    return new RefuseOutcome(csproj, sln, gitDir, gitFile, plain, File.Exists(Path.Combine(root.FullName, "p", "Keep.cs")));
                })
                .TheTest
                .ShouldPass<RefuseOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a project folder is refused", outcome.Csproj);
                    because.ItsTrue("a solution folder is refused", outcome.Sln);
                    because.ItsTrue("a repository folder is refused", outcome.GitDirectory);
                    because.ItsTrue("a worktree folder (.git file) is refused", outcome.GitFile);
                    because.ItsTrue("an ordinary folder is accepted", !outcome.Plain);
                    because.ItsTrue("nothing in a refused folder is deleted", outcome.KeptInRefused);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RefuseProjectsReposAndOtherOutputFoldersBelowTheOutputFolder()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates into folders with a .csproj, a .git and another manifest one level down",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    bool csproj = Refused(root, "dp", dir => File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "Data")).FullName, "Data.csproj"), "<Project />"));
                    bool git = Refused(root, "dg", dir => Directory.CreateDirectory(Path.Combine(dir, "lib", ".git")));
                    bool nested = Refused(root, "dm", dir => File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "Users", "Generated_Dao")).FullName, GeneratedSourceDirectory.ManifestFileName), "A.cs"));
                    return new DeepRefuseOutcome(csproj, git, nested);
                })
                .TheTest
                .ShouldPass<DeepRefuseOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a project one folder down is refused, and nothing is deleted", outcome.Csproj);
                    because.ItsTrue("a repository one folder down is refused, and nothing is deleted", outcome.Git);
                    because.ItsTrue("another output folder's manifest one folder down is refused, and nothing is deleted", outcome.NestedManifest);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RefuseALinkInsideOrAsTheOutputFolder()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates where a link inside the folder, or the folder itself, points at a sibling",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    DirectoryInfo victim = root.CreateSubdirectory("victim");
                    string listed = Path.Combine(victim.FullName, "Important.txt");
                    string headed = Path.Combine(victim.FullName, "Secret.cs");
                    File.WriteAllText(listed, "keep me");
                    File.WriteAllText(headed, Header + "class Secret {}");

                    DirectoryInfo withManifest = root.CreateSubdirectory("Generated_Dao");
                    MakeDirectoryLink(Path.Combine(withManifest.FullName, "link"), victim.FullName);
                    File.WriteAllLines(Path.Combine(withManifest.FullName, GeneratedSourceDirectory.ManifestFileName), new[] { "link/Important.txt", "link/Secret.cs" });
                    bool insideRefused = Throws(() => GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a")), withManifest.FullName));

                    DirectoryInfo noManifest = root.CreateSubdirectory("Other_Dao");
                    MakeDirectoryLink(Path.Combine(noManifest.FullName, "link"), victim.FullName);
                    bool headerRefused = Throws(() => GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a")), noManifest.FullName));

                    string linkedOutput = Path.Combine(root.FullName, "Linked_Dao");
                    MakeDirectoryLink(linkedOutput, victim.FullName);
                    bool outputRefused = Throws(() => GeneratedSourceDirectory.Replace(Stage(root, ("Secret.cs", "replaced")), linkedOutput));

                    return new LinkOutcome(insideRefused, headerRefused, outputRefused, File.Exists(listed), File.Exists(headed) && File.ReadAllText(headed).StartsWith(Header, StringComparison.Ordinal));
                })
                .TheTest
                .ShouldPass<LinkOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a link inside a folder with a manifest is refused", outcome.InsideRefused);
                    because.ItsTrue("a link inside a folder with no manifest is refused", outcome.HeaderRefused);
                    because.ItsTrue("an output folder that is itself a link is refused", outcome.OutputRefused);
                    because.ItsTrue("the manifest-listed file outside the folder survives", outcome.ListedSurvives);
                    because.ItsTrue("the header-bearing file outside the folder survives unchanged", outcome.HeadedSurvives);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RecognizeHeaderlessCompanionsOfAGeneratedClassWithoutAManifest()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates after a type was removed, over a folder with no manifest",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    DirectoryInfo output = root.CreateSubdirectory("Generated_Dao");
                    File.WriteAllText(Path.Combine(output.FullName, "Gone.cs"), Header + "class Gone {}");
                    foreach (string companion in new[] { "GoneCollection.cs", "GoneColumns.cs", "GoneWrapper.cs" })
                    {
                        File.WriteAllText(Path.Combine(output.FullName, companion), "class " + companion.Replace(".cs", string.Empty) + " {}");
                    }

                    File.WriteAllText(Path.Combine(output.FullName, "Mine.cs"), "class Mine {}");
                    File.WriteAllText(Path.Combine(output.FullName, "MineCollection.cs"), "class MineCollection {}");
                    File.WriteAllText(Path.Combine(output.FullName, "Collection.cs"), "class Collection {}");

                    GeneratedSourceDirectory.Replace(Stage(root, ("Kept.cs", "kept")), output.FullName);
                    return new CompanionOutcome(
                        new[] { "Gone.cs", "GoneCollection.cs", "GoneColumns.cs", "GoneWrapper.cs" }.Where(name => File.Exists(Path.Combine(output.FullName, name))).ToArray(),
                        new[] { "Mine.cs", "MineCollection.cs", "Collection.cs" }.All(name => File.Exists(Path.Combine(output.FullName, name))));
                })
                .TheTest
                .ShouldPass<CompanionOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the removed type's class and its header-less Collection, Columns and Wrapper are deleted (left: {string.Join(", ", outcome.GoneLeft)})", outcome.GoneLeft.Length == 0);
                    because.ItsTrue("companions of a class without the header, and a bare Collection.cs, are kept", outcome.MineKept);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RemoveASubfolderTheNewRunNoLongerWritesTo()
        {
            When.A<GeneratedSourceDirectoryShould>("regenerates without the Qi folder a previous run wrote",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    string output = Path.Combine(root.FullName, "Generated_Dao");
                    GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a"), ("Qi/A.cs", "qi")), output);
                    GeneratedSourceDirectory.Replace(Stage(root, ("A.cs", "a2")), output);
                    return Directory.Exists(Path.Combine(output, "Qi"));
                })
                .TheTest
                .ShouldPass<bool>((because, _, qiExists) =>
                {
                    because.ItsTrue("the emptied Qi folder is removed", !qiExists);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RegenerateASchemaRepositoryTwiceIntoOneFolder()
        {
            When.A<GeneratedSourceDirectoryShould>("generates a schema repository twice into the same folder with the real generator",
                () => this,
                _ =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    string output = Path.Combine(root.FullName, "Generated_Dao");
                    string[] first = Generate(output);
                    string[] second = Generate(output);
                    return new TwiceOutcome(
                        first,
                        second,
                        root.GetDirectories().Select(dir => dir.Name).ToArray(),
                        File.Exists(Path.Combine(output, GeneratedSourceDirectory.ManifestFileName)));
                })
                .TheTest
                .ShouldPass<TwiceOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the first run generated source ({outcome.First.Length} files)", outcome.First.Length > 0 && outcome.First.Contains("RegenSchemaRepository.cs"));
                    because.ItsTrue($"the second run leaves the same files, with no renamed copies ({string.Join(", ", outcome.Second)})", outcome.Second.SequenceEqual(outcome.First));
                    because.ItsTrue($"there is one output folder and no <name>_1 ({string.Join(", ", outcome.Folders)})", outcome.Folders.SequenceEqual(new[] { "Generated_Dao" }));
                    because.ItsTrue("the manifest is written", outcome.ManifestExists);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static string[] Generate(string output)
        {
            DaoRepoGenerationConfig config = new DaoRepoGenerationConfig
            {
                TypeAssembly = typeof(RegenWidget).Assembly.Location,
                SchemaName = "RegenSchema",
                FromNamespace = typeof(RegenWidget).Namespace!,
                WriteSourceTo = output,
                CheckForIds = false,
                WarningsAsErrors = false,
            };
            HandlebarsSchemaRepositoryGenerator generator = new HandlebarsSchemaRepositoryGenerator(config);
            generator.GenerateRepositorySource();
            return Directory.GetFiles(output, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(output, file).Replace('\\', '/'))
                .Where(name => name != GeneratedSourceDirectory.ManifestFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }

        private static void MakeDirectoryLink(string link, string target)
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && (ex is IOException || ex is UnauthorizedAccessException))
            {
                // Symlinks need Developer Mode or elevation on Windows; a junction doesn't, and deletion follows it the same way.
                ProcessStartInfo startInfo = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                startInfo.ArgumentList.Add("/c");
                startInfo.ArgumentList.Add("mklink");
                startInfo.ArgumentList.Add("/J");
                startInfo.ArgumentList.Add(link);
                startInfo.ArgumentList.Add(target);
                using Process process = Process.Start(startInfo)!;
                process.WaitForExit();
                if (!Directory.Exists(link))
                {
                    throw new InvalidOperationException($"Couldn't create a link at {link}: {process.StandardError.ReadToEnd()}");
                }
            }
        }

        private static bool Throws(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        private static bool Refused(DirectoryInfo root, string name, Action<string> prepare)
        {
            DirectoryInfo dir = root.CreateSubdirectory(name);
            prepare(dir.FullName);
            File.WriteAllText(Path.Combine(dir.FullName, "Keep.cs"), Header + "class Keep {}");
            try
            {
                GeneratedSourceDirectory.Replace(Stage(root, ("Keep.cs", "replaced")), dir.FullName);
                return false;
            }
            catch (InvalidOperationException)
            {
                return File.ReadAllText(Path.Combine(dir.FullName, "Keep.cs")).StartsWith(Header, StringComparison.Ordinal);
            }
        }

        private static string Stage(DirectoryInfo root, params (string Name, string Content)[] files)
        {
            DirectoryInfo staging = root.CreateSubdirectory(Path.Combine("staging", Guid.NewGuid().ToString("N")));
            foreach ((string name, string content) in files)
            {
                string path = Path.Combine(staging.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
            }

            return staging.FullName;
        }

        private static DirectoryInfo NewTempDirectory()
        {
            DirectoryInfo dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "bam-data-repositories-tests", Guid.NewGuid().ToString("N")));
            dir.Create();
            return dir;
        }

        private sealed record ReplaceOutcome(string A, string B, bool GoneExists, bool NotesExists, IReadOnlyList<string> LeftInPlace, string[] Siblings);

        private sealed record HeaderOutcome(bool OldDaoExists, bool MineExists, bool ReadmeExists, bool NewDaoExists, string[] Manifest);

        private sealed record OutsideOutcome(bool OutsideExists, bool SiblingExists);

        private sealed record DeepRefuseOutcome(bool Csproj, bool Git, bool NestedManifest);

        private sealed record LinkOutcome(bool InsideRefused, bool HeaderRefused, bool OutputRefused, bool ListedSurvives, bool HeadedSurvives);

        private sealed record CompanionOutcome(string[] GoneLeft, bool MineKept);

        private sealed record TwiceOutcome(string[] First, string[] Second, string[] Folders, bool ManifestExists);

        private sealed record RefuseOutcome(bool Csproj, bool Sln, bool GitDirectory, bool GitFile, bool Plain, bool KeptInRefused);
    }
}

namespace Bam.Data.Repositories.Tests.Regeneration
{
    /// <summary>A data class for <see cref="Bam.Data.Repositories.Tests.GeneratedSourceDirectoryShould"/>'s generate-twice test.</summary>
    public class RegenWidget
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }
}
