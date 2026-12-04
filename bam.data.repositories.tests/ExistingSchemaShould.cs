using System.Data;
using System.Data.Common;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#38: what a schema committed over an existing database gains, end to end, now that
    /// <c>ExecuteSchemaScript</c> runs each statement as its own command (bam.data#35). Both tests open a second
    /// <see cref="SQLiteDatabase"/> on the same file, as a process restarting against an existing volume does.
    /// The index test stores two types with different full names over one table, so it covers an index ensured onto a
    /// table that already exists. It does not cover adding <c>[Index]</c> to the same type in place: the generated-DAO
    /// cache keys on type and property names only, so that case reuses the old DAO (bam.data.repositories#40).
    /// </summary>
    [UnitTestMenu("Existing schema Should", Selector = "exs")]
    public class ExistingSchemaShould : UnitTestMenuContainer
    {
        private const string DatabaseName = "BamDataRepositoriesExisting";

        public ExistingSchemaShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void CreateATypeAddedToAnExistingSchema()
        {
            When.A<ExistingSchemaShould>("commits a schema for two types, writes a row, then commits it again with a third type",
                () => this,
                _ =>
                {
                    string directory = NewTempDirectory();
                    try
                    {
                        SQLiteDatabase first = new SQLiteDatabase(directory, DatabaseName);
                        new TypeSchemaScriptWriter().CommitSchema(first, typeof(ExistingSchemaAlpha), typeof(ExistingSchemaBeta));
                        first.ExecuteSql("INSERT INTO ExistingSchemaAlpha (Name) VALUES ('kept')");
                        string before = Tables(first);

                        SQLiteDatabase restarted = new SQLiteDatabase(directory, DatabaseName);
                        new TypeSchemaScriptWriter().CommitSchema(restarted, typeof(ExistingSchemaAlpha), typeof(ExistingSchemaBeta), typeof(ExistingSchemaGamma));
                        DataTable kept = restarted.GetDataTableFromReader("SELECT Name FROM ExistingSchemaAlpha", Array.Empty<DbParameter>());
                        return new AddTypeOutcome(before, Tables(restarted), kept.Rows.Count == 1 && Equals(kept.Rows[0][0], "kept"));
                    }
                    finally
                    {
                        DeleteQuietly(directory);
                    }
                })
                .TheTest
                .ShouldPass<AddTypeOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the first commit made two tables ({outcome.Before})", outcome.Before.Contains("ExistingSchemaAlpha") && outcome.Before.Contains("ExistingSchemaBeta") && !outcome.Before.Contains("ExistingSchemaGamma"));
                    because.ItsTrue($"the second commit added the third, though the first two already existed ({outcome.After})", outcome.After.Contains("ExistingSchemaGamma"));
                    because.ItsTrue("the row written before is still there", outcome.RowKept);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void CreateAnIndexAddedToATypeWhoseTableExists()
        {
            When.A<ExistingSchemaShould>("stores a type through a repository, then stores the same table's type with an [Index] added",
                () => this,
                _ =>
                {
                    string directory = NewTempDirectory();
                    try
                    {
                        DaoRepository plain = NewRepository(new SQLiteDatabase(directory, DatabaseName));
                        plain.AddType(typeof(Plain.ExistingSchemaIndexed));
                        Plain.ExistingSchemaIndexed? first = plain.Create(new Plain.ExistingSchemaIndexed { Name = "first" });
                        int before = Indexes(plain.Database, "ExistingSchemaIndexed");

                        DaoRepository indexed = NewRepository(new SQLiteDatabase(directory, DatabaseName));
                        indexed.AddType(typeof(Indexed.ExistingSchemaIndexed));
                        Indexed.ExistingSchemaIndexed? second = indexed.Create(new Indexed.ExistingSchemaIndexed { Name = "second" });
                        return new IndexOutcome(first is not null, second is not null, before, Indexes(indexed.Database, "ExistingSchemaIndexed"));
                    }
                    finally
                    {
                        DeleteQuietly(directory);
                    }
                })
                .TheTest
                .ShouldPass<IndexOutcome>((because, outcome) =>
                {
                    because.ItsTrue("both repositories stored their row", outcome.FirstStored && outcome.SecondStored);
                    because.ItsTrue($"the table had no declared index at first ({outcome.Before})", outcome.Before == 0);
                    because.ItsTrue($"ensuring the indexed type's schema created its index on the existing table ({outcome.After})", outcome.After == 1);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static string Tables(IDatabase database)
        {
            DataTable table = database.GetDataTableFromReader("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name", Array.Empty<DbParameter>());
            return string.Join(",", table.Rows.Cast<DataRow>().Select(row => row[0]?.ToString()));
        }

        private static int Indexes(IDatabase database, string tableName)
        {
            DbParameter tableNameParameter = database.ServiceProvider.Get<IParameterBuilder>().BuildParameter("@tableName", tableName);
            DataTable table = database.GetDataTableFromReader("SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = @tableName AND sql IS NOT NULL", new[] { tableNameParameter });
            return table.Rows.Count;
        }

        private static DaoRepository NewRepository(IDatabase database)
        {
            ServiceRegistry registry = new ServiceRegistry()
                .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
                .For<ISchemaProvider>().Use<SchemaProvider>()
                .For<IDaoGenerator>().Use<DaoGenerator>()
                .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
            return new DaoRepository(registry.Get<ISchemaProvider>(), registry.Get<IDaoGenerator>(), registry.Get<IWrapperGenerator>(), database, null);
        }

        private static string NewTempDirectory()
        {
            string directory = Path.Combine(Path.GetTempPath(), "bam_data_repositories_tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        /// <summary>Best effort: a pooled SQLite connection can still hold a file open, and a leftover temp folder fails nothing.</summary>
        private static void DeleteQuietly(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        private sealed record AddTypeOutcome(string Before, string After, bool RowKept);

        private sealed record IndexOutcome(bool FirstStored, bool SecondStored, int Before, int After);
    }

    public class ExistingSchemaAlpha
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    public class ExistingSchemaBeta
    {
        public ulong Id { get; set; }

        public string Title { get; set; } = string.Empty;
    }

    public class ExistingSchemaGamma
    {
        public ulong Id { get; set; }

        public string Label { get; set; } = string.Empty;
    }
}

namespace Bam.Data.Repositories.Tests.Plain
{
    /// <summary>The type as first deployed: no index.</summary>
    public class ExistingSchemaIndexed
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }
}

namespace Bam.Data.Repositories.Tests.Indexed
{
    /// <summary>
    /// The same table, declared by a type with a different full name that adds an index. A different full name
    /// changes the generated-DAO cache key; the same type changed in place would not (bam.data.repositories#40).
    /// </summary>
    public class ExistingSchemaIndexed
    {
        public ulong Id { get; set; }

        [Index]
        public string Name { get; set; } = string.Empty;
    }
}
