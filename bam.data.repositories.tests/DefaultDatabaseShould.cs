using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#33 and #28: DaoRepository picks its default sys database on first read of Database, not in
    /// its constructors. A database set by the caller is the only one ever made, and the default follows the final schema
    /// name.
    /// </summary>
    [UnitTestMenu("DaoRepository default database Should", Selector = "dds")]
    public class DefaultDatabaseShould : UnitTestMenuContainer
    {
        public DefaultDatabaseShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void CreateNothingUnderTheDataRootWhenTheCallerSetsItsOwnDatabase()
        {
            When.A<DefaultDatabaseShould>("points the data root at a folder that doesn't exist, builds repositories both ways, sets their databases and stores a row",
                () => this,
                _ => WithDataRoot(root =>
                {
                    DaoRepository repository = NewRepository();
                    repository.Database = new SQLiteDatabase(NewTempDirectory(), "OwnDatabase");
                    repository.AddType(typeof(DefaultDatabaseThingA));
                    DefaultDatabaseThingA? stored = repository.Create(new DefaultDatabaseThingA { Name = "a" });

                    DaoRepository withDatabase = NewRepository(new SQLiteDatabase(NewTempDirectory(), "PassedDatabase"));

                    GeneratedStyleRepository generated = new GeneratedStyleRepository();
                    generated.Database = new SQLiteDatabase(NewTempDirectory(), "GeneratedOwnDatabase");

                    return new OwnDatabaseOutcome(stored?.Id ?? 0, repository.LastException?.Message, Directory.Exists(root),
                        DatabaseName(withDatabase), DatabaseName(generated));
                }))
                .TheTest
                .ShouldPass<OwnDatabaseOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository stored its row in its own database ({outcome.StoredId}): {outcome.Error}", outcome.StoredId > 0);
                    because.ItsTrue("and nothing was created under the data root", !outcome.DataRootExists);
                    because.ItsTrue($"a database passed to the constructor is the one used ({outcome.PassedName})", outcome.PassedName == "PassedDatabase");
                    because.ItsTrue($"so is one set on a generated-style repository ({outcome.GeneratedName})", outcome.GeneratedName == "GeneratedOwnDatabase");
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void PickTheDefaultFromTheFinalSchemaNameOnFirstUse()
        {
            When.A<DefaultDatabaseShould>("builds two repositories with different types and one generated-style repository, all on their default databases",
                () => this,
                _ => WithDataRoot(root =>
                {
                    DaoRepository first = NewRepository();
                    DaoRepository second = NewRepository();
                    GeneratedStyleRepository generated = new GeneratedStyleRepository();
                    bool createdBeforeUse = Directory.Exists(root);

                    first.AddType(typeof(DefaultDatabaseThingA));
                    second.AddType(typeof(DefaultDatabaseThingB));
                    DefaultDatabaseThingA? a = first.Create(new DefaultDatabaseThingA { Name = "a" });
                    DefaultDatabaseThingB? b = second.Create(new DefaultDatabaseThingB { Title = "b" });

                    return new DefaultOutcome(createdBeforeUse, DatabaseFile(first), DatabaseFile(second), DatabaseFile(generated),
                        first.SchemaName, second.SchemaName, a?.Id ?? 0, b?.Id ?? 0, first.LastException?.Message ?? second.LastException?.Message,
                        Path.GetFullPath(root));
                }))
                .TheTest
                .ShouldPass<DefaultOutcome>((because, outcome) =>
                {
                    because.ItsTrue("nothing is created under the data root before a repository is used", !outcome.CreatedBeforeUse);
                    because.ItsTrue($"each repository stored its row on its default database ({outcome.FirstId}, {outcome.SecondId}): {outcome.Error}", outcome.FirstId > 0 && outcome.SecondId > 0);
                    because.ItsTrue($"the defaults are under the data root ({outcome.FirstFile})", outcome.FirstFile.StartsWith(outcome.Root, StringComparison.OrdinalIgnoreCase));
                    because.ItsTrue($"different type sets get different files ({outcome.FirstFile} vs {outcome.SecondFile})", !string.Equals(outcome.FirstFile, outcome.SecondFile, StringComparison.OrdinalIgnoreCase));
                    because.ItsTrue($"each named for the final schema name ({outcome.FirstSchema})", Path.GetFileName(outcome.FirstFile).Contains(outcome.FirstSchema, StringComparison.Ordinal)
                        && Path.GetFileName(outcome.SecondFile).Contains(outcome.SecondSchema, StringComparison.Ordinal));
                    because.ItsTrue($"a generated-style repository keeps the default named for its type alone ({outcome.GeneratedFile})",
                        Path.GetFileNameWithoutExtension(outcome.GeneratedFile) == typeof(GeneratedStyleRepository).FullName);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void PickTheSameDefaultWhicheverMethodRunsFirst()
        {
            When.A<DefaultDatabaseShould>("starts repositories with RetrieveAll and with Create, on the same and on different type sets",
                () => this,
                _ => WithDataRoot(root =>
                {
                    DaoRepository createFirst = NewRepository();
                    createFirst.AddType(typeof(DefaultDatabaseThingA));
                    DefaultDatabaseThingA? a = createFirst.Create(new DefaultDatabaseThingA { Name = "a" });

                    DaoRepository retrieveFirst = NewRepository();
                    retrieveFirst.AddType(typeof(DefaultDatabaseThingA));
                    int seen = retrieveFirst.RetrieveAll(typeof(DefaultDatabaseThingA)).Count();

                    DaoRepository otherRetrieveFirst = NewRepository();
                    otherRetrieveFirst.AddType(typeof(DefaultDatabaseThingB));
                    otherRetrieveFirst.RetrieveAll(typeof(DefaultDatabaseThingB)).Count();

                    DaoRepository readFirst = NewRepository();
                    readFirst.AddType(typeof(DefaultDatabaseThingB));
                    string readFirstFile = DatabaseFile(readFirst);

                    return new OrderOutcome(DatabaseFile(createFirst), DatabaseFile(retrieveFirst), DatabaseFile(otherRetrieveFirst),
                        readFirstFile, a?.Id ?? 0, seen);
                }))
                .TheTest
                .ShouldPass<OrderOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"RetrieveAll first picks the same file as Create first ({outcome.RetrieveFirstFile} vs {outcome.CreateFirstFile})",
                        string.Equals(outcome.RetrieveFirstFile, outcome.CreateFirstFile, StringComparison.OrdinalIgnoreCase));
                    because.ItsTrue($"and so sees the row Create stored ({outcome.Seen})", outcome.CreatedId > 0 && outcome.Seen == 1);
                    because.ItsTrue($"another type set read first gets another file ({outcome.OtherRetrieveFirstFile})",
                        !string.Equals(outcome.OtherRetrieveFirstFile, outcome.CreateFirstFile, StringComparison.OrdinalIgnoreCase));
                    because.ItsTrue($"reading Database itself after AddType picks the same file as the type set's first use ({outcome.ReadFirstFile})",
                        string.Equals(outcome.ReadFirstFile, outcome.OtherRetrieveFirstFile, StringComparison.OrdinalIgnoreCase));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void CloseTheTypeSetOnTheFirstReadOfADefaultDatabase()
        {
            When.A<DefaultDatabaseShould>("adds a type, reads the default Database, adds a second type, then stores one of each",
                () => this,
                _ => WithDataRoot(root =>
                {
                    DaoRepository repository = NewRepository();
                    repository.AddType(typeof(DefaultDatabaseThingA));
                    string file = DatabaseFile(repository);
                    string schemaAtRead = repository.SchemaName;
                    repository.AddType(typeof(DefaultDatabaseThingB));
                    DefaultDatabaseThingA? a = repository.Create(new DefaultDatabaseThingA { Name = "a" });
                    DefaultDatabaseThingB? b = repository.Create(new DefaultDatabaseThingB { Title = "b" });
                    return new LateTypeOutcome(schemaAtRead, repository.SchemaName, file, DatabaseFile(repository), a?.Id ?? 0, b is null);
                }))
                .TheTest
                .ShouldPass<LateTypeOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the schema name stays the one fixed at the read ({outcome.SchemaAtRead})", outcome.SchemaAtRead == outcome.SchemaAfter);
                    because.ItsTrue("and so does the database file", string.Equals(outcome.FileAtRead, outcome.FileAfter, StringComparison.OrdinalIgnoreCase));
                    because.ItsTrue($"a type added before the read is stored ({outcome.AId})", outcome.AId > 0);
                    because.ItsTrue("a type added after it is not (documented; bam.data.repositories#36)", outcome.BRefused);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void NeverReplaceAnExplicitDatabase()
        {
            When.A<DefaultDatabaseShould>("sets a database, adds types and reads it again; then sets null and reads again",
                () => this,
                _ => WithDataRoot(root =>
                {
                    DaoRepository repository = NewRepository();
                    SQLiteDatabase own = new SQLiteDatabase(NewTempDirectory(), "Explicit");
                    repository.Database = own;
                    repository.AddType(typeof(DefaultDatabaseThingA));
                    repository.AddType(typeof(DefaultDatabaseThingB));
                    bool kept = ReferenceEquals(repository.Database, own);
                    bool rootUntouched = !Directory.Exists(root);
                    repository.Database = null;
                    IDatabase reset = repository.Database;
                    return new ExplicitOutcome(kept, rootUntouched, reset is not null && !ReferenceEquals(reset, own), DatabaseFile(repository), Path.GetFullPath(root));
                }))
                .TheTest
                .ShouldPass<ExplicitOutcome>((because, outcome) =>
                {
                    because.ItsTrue("an explicit database survives adding types", outcome.Kept);
                    because.ItsTrue("without the default ever being made", outcome.RootUntouched);
                    because.ItsTrue($"setting null goes back to the default ({outcome.ResetFile})", outcome.ResetIsDefault && outcome.ResetFile.StartsWith(outcome.Root, StringComparison.OrdinalIgnoreCase));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        /// <summary>
        /// Runs the action with DataSourceProvider.Current's data root pointed at a folder that doesn't exist yet, then puts
        /// the root back and removes what the test made. The data root is process-wide, so these tests rely on bamtest
        /// running tests one at a time.
        /// </summary>
        private static T WithDataRoot<T>(Func<string, T> action)
        {
            string root = Path.Combine(TestRoot, "data_root_" + Guid.NewGuid().ToString("N"));
            string previous = DataSourceProvider.Current.DataRootDirectory;
            DataSourceProvider.Current.DataRootDirectory = root;
            try
            {
                return action(root);
            }
            finally
            {
                DataSourceProvider.Current.DataRootDirectory = previous;
                DeleteQuietly(root);
                foreach (string directory in OwnDirectories)
                {
                    DeleteQuietly(directory);
                }

                OwnDirectories.Clear();
            }
        }

        private static readonly string TestRoot = Path.Combine(Path.GetTempPath(), "bam_data_repositories_tests");

        private static readonly List<string> OwnDirectories = new List<string>();

        /// <summary>
        /// Best effort: a pooled SQLite connection can still hold a file open, and a leftover temp folder fails nothing.
        /// </summary>
        private static void DeleteQuietly(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static DaoRepository NewRepository(IDatabase? database = null)
        {
            ServiceRegistry registry = new ServiceRegistry()
                .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
                .For<ISchemaProvider>().Use<SchemaProvider>()
                .For<IDaoGenerator>().Use<DaoGenerator>()
                .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
            if (database is null)
            {
                return registry.Get<DaoRepository>();
            }

            return new DaoRepository(registry.Get<ISchemaProvider>(), registry.Get<IDaoGenerator>(), registry.Get<IWrapperGenerator>(), database, null);
        }

        private static string NewTempDirectory()
        {
            string directory = Path.Combine(TestRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            OwnDirectories.Add(directory);
            return directory;
        }

        private static string DatabaseFile(DaoRepository repository)
        {
            return Path.GetFullPath((repository.Database as SQLiteDatabase)?.DatabaseFile?.FullName ?? string.Empty);
        }

        private static string DatabaseName(DaoRepository repository)
        {
            return Path.GetFileNameWithoutExtension((repository.Database as SQLiteDatabase)?.DatabaseFile?.FullName ?? string.Empty);
        }

        private sealed record OwnDatabaseOutcome(ulong StoredId, string? Error, bool DataRootExists, string PassedName, string GeneratedName);

        private sealed record DefaultOutcome(bool CreatedBeforeUse, string FirstFile, string SecondFile, string GeneratedFile, string FirstSchema, string SecondSchema,
            ulong FirstId, ulong SecondId, string? Error, string Root);

        private sealed record OrderOutcome(string CreateFirstFile, string RetrieveFirstFile, string OtherRetrieveFirstFile, string ReadFirstFile,
            ulong CreatedId, int Seen);

        private sealed record LateTypeOutcome(string SchemaAtRead, string SchemaAfter, string FileAtRead, string FileAfter, ulong AId, bool BRefused);

        private sealed record ExplicitOutcome(bool Kept, bool RootUntouched, bool ResetIsDefault, string ResetFile, string Root);
    }

    /// <summary>
    /// Built the way a generated schema repository is: the parameterless constructor, then a schema name of its own.
    /// </summary>
    public class GeneratedStyleRepository : DaoRepository
    {
        public GeneratedStyleRepository()
        {
            SchemaName = "GeneratedStyle";
        }
    }

    public class DefaultDatabaseThingA
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = null!;
    }

    public class DefaultDatabaseThingB
    {
        public ulong Id { get; set; }

        public string Title { get; set; } = null!;
    }
}
