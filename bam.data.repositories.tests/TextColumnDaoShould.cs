using System.Reflection;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.generators#44: a POCO's <see cref="TextColumnAttribute"/> reaches the DAO generated for it at run time.
    /// </summary>
    [UnitTestMenu("Text column DAO should", Selector = "tcd")]
    public class TextColumnDaoShould : UnitTestMenuContainer
    {
        public TextColumnDaoShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void GenerateTextColumnsAndStoreLongText()
        {
            When.A<DaoRepository>("generates a DAO for a POCO with [TextColumn] properties and stores 10,000 characters through it",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(LongTextThing));
                        Type daoType = repository.GetDaoType(typeof(LongTextThing));
                        LongTextThing saved = repository.Save(new LongTextThing { Name = "trace", StackTrace = new string('x', 10000), Summary = "short" });
                        LongTextThing? loaded = repository.Retrieve<LongTextThing>(saved.Uuid);
                        return new DaoOutcome(
                            Describe(daoType, nameof(LongTextThing.StackTrace)),
                            Describe(daoType, nameof(LongTextThing.Summary)),
                            Describe(daoType, nameof(LongTextThing.Name)),
                            loaded?.StackTrace?.Length ?? -1,
                            repository.LastException?.Message);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<DaoOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository raised no exception ({outcome.LastException})", outcome.LastException is null);
                    because.ItsTrue($"[TextColumn] generates a Text column with no length ({outcome.StackTrace})", outcome.StackTrace == "Text()");
                    because.ItsTrue($"[TextColumn(MaxLength = 16000)] generates VarChar(16000) ({outcome.Summary})", outcome.Summary == "VarChar(16000)");
                    because.ItsTrue($"an unmarked string stays VarChar(4000) ({outcome.Name})", outcome.Name == "VarChar(4000)");
                    because.ItsTrue($"all 10,000 characters round-trip ({outcome.StoredLength})", outcome.StoredLength == 10000);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static string Describe(Type daoType, string propertyName)
        {
            ColumnAttribute? column = daoType.GetProperty(propertyName)?.GetCustomAttribute<ColumnAttribute>();
            return column is null ? "missing" : $"{column.DbDataType}({column.MaxLength})";
        }

        private static DaoRepository NewSqliteRepository()
        {
            ServiceRegistry registry = new ServiceRegistry()
                .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
                .For<ISchemaProvider>().Use<SchemaProvider>()
                .For<IDaoGenerator>().Use<DaoGenerator>()
                .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
            string directory = Path.Combine(Path.GetTempPath(), "bam_data_repositories_tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(directory);
            DaoRepository repository = registry.Get<DaoRepository>();
            repository.Database = new SQLiteDatabase(directory, "TextColumnDao");
            return repository;
        }

        private static void Cleanup(DaoRepository repository)
        {
            try
            {
                string directory = Path.GetDirectoryName((repository.Database as SQLiteDatabase)?.DatabaseFile?.FullName) ?? string.Empty;
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (IOException)
            {
                // best effort: SQLite may still hold the file briefly
            }
        }

        private sealed record DaoOutcome(string StackTrace, string Summary, string Name, int StoredLength, string? LastException);
    }

    public class LongTextThing : RepoData
    {
        public string Name { get; set; } = null!;

        [TextColumn]
        public string? StackTrace { get; set; }

        [TextColumn(MaxLength = 16000)]
        public string? Summary { get; set; }
    }
}
