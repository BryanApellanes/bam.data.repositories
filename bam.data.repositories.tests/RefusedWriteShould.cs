using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#26: when the database refuses a write, DaoRepository reports it (null, with the database's
    /// error in LastException) instead of returning a POCO for a row that was never stored.
    /// </summary>
    [UnitTestMenu("Refused write Should", Selector = "rws")]
    public class RefusedWriteShould : UnitTestMenuContainer
    {
        public RefusedWriteShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void ReportARefusedInsertAndUpdate()
        {
            When.A<DaoRepository>("stores a row, then writes again after the database has lost the table",
                () => NewSqliteRepository(),
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(RefusedThing));
                        RefusedThing? stored = repository.Create(new RefusedThing { Name = "first" });
                        Exception? beforeRefusal = repository.LastException;

                        // Make the database refuse every later write to this table.
                        repository.Database.ExecuteSql("DROP TABLE RefusedThing");

                        RefusedThing? refusedCreate = repository.Create(new RefusedThing { Name = "second" });
                        string? createError = repository.LastException?.Message;
                        string? createErrorType = repository.LastException?.GetType().Name;

                        stored!.Name = "renamed";
                        RefusedThing? refusedUpdate = repository.Update(stored);
                        string? updateError = repository.LastException?.Message;

                        return new RefusedWriteOutcome(stored.Id, beforeRefusal?.Message, refusedCreate is null, createError, createErrorType, refusedUpdate is null, updateError);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<RefusedWriteOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the first row was stored ({outcome.StoredId}) without error: {outcome.BeforeRefusal}", outcome.StoredId > 0 && outcome.BeforeRefusal == null);
                    because.ItsTrue("a refused insert returns null instead of the POCO", outcome.CreateReturnedNull);
                    because.ItsTrue($"and records the database's own error, not the reflection wrapper ({outcome.CreateErrorType}: {outcome.CreateError})",
                        outcome.CreateError != null && outcome.CreateError.Contains("RefusedThing") && outcome.CreateErrorType != "TargetInvocationException");
                    because.ItsTrue($"a refused update returns null and records the database's error too ({outcome.UpdateError})", outcome.UpdateReturnedNull && outcome.UpdateError != null && outcome.UpdateError.Contains("RefusedThing"));
                })
                .SoBeHappy()
                .UnlessItFailed();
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
            repository.Database = new SQLiteDatabase(directory, "RefusedWrite");
            // An explicit name keeps this test's DAO assembly its own, whatever other tests in the process registered.
            repository.SchemaName = "RefusedWrite" + Guid.NewGuid().ToString("N");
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
                // SQLite may still hold the file briefly; a leftover temp directory is harmless.
            }
        }

        private sealed record RefusedWriteOutcome(ulong StoredId, string? BeforeRefusal, bool CreateReturnedNull, string? CreateError, string? CreateErrorType, bool UpdateReturnedNull, string? UpdateError);
    }

    public class RefusedThing
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = null!;
    }
}
