using Bam.DependencyInjection;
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

        private sealed record RefuseOutcome(bool Csproj, bool Sln, bool GitDirectory, bool GitFile, bool Plain, bool KeptInRefused);
    }
}
