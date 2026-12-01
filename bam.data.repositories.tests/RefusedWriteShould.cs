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
            When.A<DaoRepository>("stores two rows under a unique index on Name, then inserts a duplicate and updates the second row to a duplicate",
                () => NewSqliteRepository(),
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(RefusedThing));
                        RefusedThing? stored = repository.Create(new RefusedThing { Name = "first" });
                        // The table exists now; make the database refuse a duplicate Name. The table stays, so both refusals
                        // below come from the DAO's Save, not from a missing table.
                        repository.Database.ExecuteSql("CREATE UNIQUE INDEX UX_RefusedThing_Name ON RefusedThing(Name)");
                        RefusedThing? other = repository.Create(new RefusedThing { Name = "other" });
                        Exception? beforeRefusal = repository.LastException;

                        RefusedThing? refusedCreate = repository.Create(new RefusedThing { Name = "first" });
                        string? createError = repository.LastException?.Message;
                        string? createErrorType = repository.LastException?.GetType().Name;

                        // Loading the row by id succeeds; only the save is refused.
                        other!.Name = "first";
                        RefusedThing? refusedUpdate = repository.Update(other);
                        string? updateError = repository.LastException?.Message;
                        string? updateErrorType = repository.LastException?.GetType().Name;

                        int stillStored = repository.Query<RefusedThing>(t => t.Name == "first").Count();

                        return new RefusedWriteOutcome(stored!.Id, other.Id, beforeRefusal?.Message, refusedCreate is null, createError, createErrorType,
                            refusedUpdate is null, updateError, updateErrorType, stillStored);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<RefusedWriteOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"both rows were stored ({outcome.StoredId}, {outcome.OtherId}) without error: {outcome.BeforeRefusal}",
                        outcome.StoredId > 0 && outcome.OtherId > 0 && outcome.BeforeRefusal == null);
                    because.ItsTrue("a duplicate insert returns null instead of the POCO", outcome.CreateReturnedNull);
                    because.ItsTrue($"and records the database's unique-constraint error, not the reflection wrapper ({outcome.CreateErrorType}: {outcome.CreateError})",
                        outcome.CreateError != null && outcome.CreateError.Contains("UNIQUE") && outcome.CreateErrorType != "TargetInvocationException");
                    because.ItsTrue($"an update to a duplicate returns null with the same kind of error ({outcome.UpdateErrorType}: {outcome.UpdateError})",
                        outcome.UpdateReturnedNull && outcome.UpdateError != null && outcome.UpdateError.Contains("UNIQUE") && outcome.UpdateErrorType != "TargetInvocationException");
                    because.ItsTrue($"and only the original row holds the name ({outcome.StillStored})", outcome.StillStored == 1);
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

        private sealed record RefusedWriteOutcome(ulong StoredId, ulong OtherId, string? BeforeRefusal, bool CreateReturnedNull, string? CreateError, string? CreateErrorType,
            bool UpdateReturnedNull, string? UpdateError, string? UpdateErrorType, int StillStored);
    }

    public class RefusedThing
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = null!;
    }
}
