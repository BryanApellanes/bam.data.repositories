using System.Reflection;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#20: <c>LoadByKey</c> finds a stored <see cref="RepoData"/> row, and
    /// <see cref="KeyedAuditRepoData.SaveByKey{T}"/> updates it in place instead of inserting a duplicate.
    /// </summary>
    [UnitTestMenu("KeyedAuditRepoData Should", Selector = "kards")]
    public class KeyedAuditRepoDataShould : UnitTestMenuContainer
    {
        public KeyedAuditRepoDataShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void LoadAStoredRowByItsKey()
        {
            When.A<MemoryRepository>("saves a keyed row, then loads it by key from the repository and from a fresh instance",
                () => new MemoryRepository(),
                repository =>
                {
                    KeyedThing saved = repository.Save(new KeyedThing { Name = "alpha", Note = "first" });
                    KeyedThing probe = new KeyedThing { Name = "alpha" };
                    KeyedThing? byRepository = repository.LoadByKey<KeyedThing>(probe.Key);
                    KeyedThing? byInstance = probe.LoadByKey<KeyedThing>(repository);
                    return new LoadOutcome(
                        saved.Uuid,
                        byRepository?.Uuid,
                        byInstance?.Note,
                        probe.Uuid,
                        probe.Cuid == saved.Cuid,
                        repository.LoadByKey<KeyedThing>(new KeyedThing { Name = "missing" }.Key) is null);
                })
                .TheTest
                .ShouldPass<LoadOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository finds the row by key ({outcome.ByRepositoryUuid})", outcome.ByRepositoryUuid == outcome.SavedUuid);
                    because.ItsTrue($"a fresh instance with the same key finds it too ({outcome.ByInstanceNote})", outcome.ByInstanceNote == "first");
                    because.ItsTrue($"loading copies the stored uuid onto the caller ({outcome.ProbeUuid})", outcome.ProbeUuid == outcome.SavedUuid);
                    because.ItsTrue("and the stored cuid", outcome.ProbeCuidMatches);
                    because.ItsTrue("a key nobody stored still finds nothing", outcome.MissingIsNull);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void UpdateTheStoredRowWhenSavedByKeyAgain()
        {
            When.A<MemoryRepository>("saves by key twice with the same composite key and different values",
                () => new MemoryRepository(),
                repository =>
                {
                    KeyedThing first = new KeyedThing { Name = "alpha", Note = "first", CreatedBy = "alice", Created = FirstCreated, Deleted = FirstDeleted }
                        .SaveByKey<KeyedThing>(repository)!;
                    KeyedThing second = new KeyedThing { Name = "alpha", Note = "second", CreatedBy = "mallory", Created = FirstCreated.AddDays(1) }
                        .SaveByKey<KeyedThing>(repository)!;
                    KeyedThing stored = repository.RetrieveAll<KeyedThing>().Single();
                    return new UpsertOutcome(repository.CountOf<KeyedThing>(), stored.Note, stored.Id == first.Id, second.Uuid == first.Uuid, second.Cuid == first.Cuid,
                        stored.Created, stored.CreatedBy, stored.Deleted);
                })
                .TheTest
                .ShouldPass<UpsertOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"one row is stored, not two ({outcome.Rows})", outcome.Rows == 1);
                    because.ItsTrue($"it carries the second save's values ({outcome.Note})", outcome.Note == "second");
                    because.ItsTrue("it keeps the first save's id", outcome.KeepsId);
                    because.ItsTrue("and its uuid and cuid", outcome.KeepsUuid && outcome.KeepsCuid);
                    because.ItsTrue($"it keeps the first save's created time ({outcome.Created:O})", outcome.Created == FirstCreated);
                    because.ItsTrue($"and who created it ({outcome.CreatedBy})", outcome.CreatedBy == "alice");
                    because.ItsTrue($"an upsert doesn't revive a soft-deleted row ({outcome.Deleted:O})", outcome.Deleted == FirstDeleted);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void KeyOnlyWhatTheTypeDeclares()
        {
            When.A<KeyedThing>("computes keys for instances that share or differ in their declared key",
                () => new KeyedThing { Name = "alpha", Note = "first" },
                first =>
                {
                    KeyedThing same = new KeyedThing { Name = "alpha", Note = "different note" };
                    KeyedThing other = new KeyedThing { Name = "beta" };
                    UnkeyedThing unkeyedOne = new UnkeyedThing();
                    UnkeyedThing unkeyedTwo = new UnkeyedThing();
                    return new KeyOutcome(
                        first.CompositeKeyProperties,
                        first.Key == same.Key,
                        first.CompositeKey == same.CompositeKey,
                        first.Key != other.Key,
                        unkeyedOne.CompositeKeyProperties,
                        unkeyedOne.Key != unkeyedTwo.Key,
                        first.Equals(same) && first.GetHashCode() == same.GetHashCode(),
                        !first.Equals(other),
                        !unkeyedOne.Equals(unkeyedTwo));
                })
                .TheTest
                .ShouldPass<KeyOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"a declared key leaves RepoData's uuid and cuid out ({string.Join(",", outcome.DeclaredProperties)})",
                        outcome.DeclaredProperties.SequenceEqual(new[] { "Name" }));
                    because.ItsTrue("two instances with the same declared values have the same key", outcome.SameKey && outcome.SameCompositeKey);
                    because.ItsTrue("different declared values give different keys", outcome.DifferentKey);
                    because.ItsTrue($"a type that declares no key still keys on uuid and cuid ({string.Join(",", outcome.UnkeyedProperties)})",
                        outcome.UnkeyedProperties.SequenceEqual(new[] { "Cuid", "Uuid" }));
                    because.ItsTrue("so its instances stay distinct", outcome.UnkeyedDistinct);
                    because.ItsTrue("instances with the same declared key are equal and hash alike", outcome.SameKeyEqual);
                    because.ItsTrue("different declared keys are not equal", outcome.DifferentKeyNotEqual);
                    because.ItsTrue("an undeclared type's instances are not equal", outcome.UnkeyedNotEqual);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void LoadAndUpsertByKeyThroughASqliteDaoRepository()
        {
            When.A<DaoRepository>("saves by key twice and loads by key through a runtime-generated DAO repository on SQLite",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(KeyedThing));
                        KeyedThing first = new KeyedThing { Name = "alpha", Note = "first", CreatedBy = "alice" }.SaveByKey<KeyedThing>(repository)!;
                        new KeyedThing { Name = "alpha", Note = "second", CreatedBy = "mallory" }.SaveByKey<KeyedThing>(repository);
                        KeyedThing? loaded = repository.LoadByKey<KeyedThing>(new KeyedThing { Name = "alpha" }.Key);
                        return new SqliteOutcome(
                            repository.Query<KeyedThing>(new Dictionary<string, object> { { nameof(KeyedThing.Name), "alpha" } }).Count(),
                            loaded?.Note,
                            loaded?.Uuid == first.Uuid,
                            loaded?.CreatedBy,
                            repository.LoadByKey<KeyedThing>(new KeyedThing { Name = "missing" }.Key) is null,
                            repository.LastException?.Message);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<SqliteOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository raised no exception ({outcome.LastException})", outcome.LastException is null);
                    because.ItsTrue($"one row is stored on SQLite, not two ({outcome.Rows})", outcome.Rows == 1);
                    because.ItsTrue($"LoadByKey finds it with the second save's values ({outcome.Note})", outcome.Note == "second");
                    because.ItsTrue("it is the first save's row", outcome.SameUuid);
                    because.ItsTrue($"its creator is kept ({outcome.CreatedBy})", outcome.CreatedBy == "alice");
                    because.ItsTrue("a key nobody stored finds nothing", outcome.MissingIsNull);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RekeyRowsStoredUnderAnOldKey()
        {
            When.A<DaoRepository>("stores a row under stale keys on SQLite, re-keys it, then re-keys again",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(KeyedThing));
                        KeyedThing saved = repository.Save(new KeyedThing { Name = "alpha", Note = "first", CreatedBy = "alice", Created = FirstCreated });
                        KeyedThing stale = repository.Retrieve<KeyedThing>(saved.Uuid)!;
                        stale.Key = 42;
                        stale.CompositeKey = "a key from the old encoding";
                        repository.Save(stale);
                        ulong currentKey = new KeyedThing { Name = "alpha" }.Key;
                        bool invisibleBefore = repository.LoadByKey<KeyedThing>(currentKey) is null;
                        int firstRun = CompositeKeyMigration.Rekey<KeyedThing>(repository);
                        int secondRun = CompositeKeyMigration.Rekey<KeyedThing>(repository);
                        KeyedThing? loaded = repository.LoadByKey<KeyedThing>(currentKey);
                        return new RekeyOutcome(invisibleBefore, firstRun, secondRun, loaded?.Uuid == saved.Uuid, loaded?.Note, loaded?.CreatedBy, loaded?.Created,
                            loaded?.CompositeKey == new KeyedThing { Name = "alpha" }.CompositeKey, repository.RetrieveAll(typeof(KeyedThing)).Count(), repository.LastException?.Message);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<RekeyOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository raised no exception ({outcome.LastException})", outcome.LastException is null);
                    because.ItsTrue("before re-keying, LoadByKey can't see the stale row", outcome.InvisibleBefore);
                    because.ItsTrue($"the first run re-keys the one row ({outcome.FirstRun})", outcome.FirstRun == 1);
                    because.ItsTrue($"a second run changes nothing ({outcome.SecondRun})", outcome.SecondRun == 0);
                    because.ItsTrue("LoadByKey then finds the same row", outcome.SameUuid);
                    because.ItsTrue($"with its values ({outcome.Note})", outcome.Note == "first");
                    because.ItsTrue($"it keeps its creator and created time ({outcome.CreatedBy}, {outcome.Created:O})", outcome.CreatedBy == "alice" && outcome.Created == FirstCreated);
                    because.ItsTrue("its stored composite key is the current one", outcome.CompositeKeyCurrent);
                    because.ItsTrue($"nothing was added or deleted ({outcome.Rows})", outcome.Rows == 1);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void LeaveADateKeyedRowAloneWhenRekeying()
        {
            When.A<DaoRepository>("saves a row keyed by a Utc DateTime on SQLite, then re-keys it twice",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(DatedKeyedThing));
                        DateTime when = new DateTime(2026, 12, 7, 18, 30, 0, 123, DateTimeKind.Utc);
                        DatedKeyedThing saved = repository.Save(new DatedKeyedThing { Amount = 1.50m, When = when });
                        int firstRun = CompositeKeyMigration.Rekey<DatedKeyedThing>(repository);
                        int secondRun = CompositeKeyMigration.Rekey<DatedKeyedThing>(repository);
                        DatedKeyedThing? loaded = repository.LoadByKey<DatedKeyedThing>(new DatedKeyedThing { Amount = 1.5m, When = when }.Key);
                        return new DateRekeyOutcome(firstRun, secondRun, loaded?.Uuid == saved.Uuid, repository.LastException?.Message);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<DateRekeyOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository raised no exception ({outcome.LastException})", outcome.LastException is null);
                    because.ItsTrue($"the first run finds the stored key current ({outcome.FirstRun})", outcome.FirstRun == 0);
                    because.ItsTrue($"the second does too ({outcome.SecondRun})", outcome.SecondRun == 0);
                    because.ItsTrue("LoadByKey with a fresh Utc instance finds the row", outcome.Found);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void StopBeforeSavingWhenTwoRowsWouldShareAKey()
        {
            When.A<DaoRepository>("re-keys two rows stored under stale keys whose values, 1.5m and 1.50m, now key alike",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(AmountKeyedThing));
                        AmountKeyedThing first = repository.Save(new AmountKeyedThing { Amount = 1.5m });
                        AmountKeyedThing second = repository.Save(new AmountKeyedThing { Amount = 1.50m });
                        foreach ((AmountKeyedThing saved, ulong staleKey) in new[] { (first, 101UL), (second, 102UL) })
                        {
                            AmountKeyedThing stale = repository.Retrieve<AmountKeyedThing>(saved.Uuid)!;
                            stale.Key = staleKey;
                            stale.CompositeKey = $"old key {staleKey}";
                            repository.Save(stale);
                        }

                        string error = string.Empty;
                        try
                        {
                            CompositeKeyMigration.Rekey<AmountKeyedThing>(repository);
                        }
                        catch (CompositeKeyMigrationException ex)
                        {
                            error = ex.Message;
                        }
                        DaoRepository fresh = NewRepositoryOver(repository.Database);
                        fresh.AddType(typeof(AmountKeyedThing));
                        AmountKeyedThing? firstAfter = fresh.Retrieve<AmountKeyedThing>(first.Uuid);
                        AmountKeyedThing? secondAfter = fresh.Retrieve<AmountKeyedThing>(second.Uuid);
                        return new CollisionOutcome(error, first.Uuid, second.Uuid, firstAfter?.Key, secondAfter?.Key, firstAfter?.CompositeKey,
                            repository.RetrieveAll(typeof(AmountKeyedThing)).Count());
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<CollisionOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"Rekey refuses, naming both rows ({outcome.Error})",
                        outcome.Error.Contains("would share the key") && outcome.Error.Contains(outcome.FirstUuid) && outcome.Error.Contains(outcome.SecondUuid));
                    because.ItsTrue($"neither row was saved: their stale keys remain ({outcome.FirstKey}, {outcome.SecondKey}, {outcome.FirstCompositeKey})",
                        outcome.FirstKey == 101UL && outcome.SecondKey == 102UL && outcome.FirstCompositeKey == "old key 101");
                    because.ItsTrue($"both rows are still there ({outcome.Rows})", outcome.Rows == 2);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void ReportASaveThatFailsPartwayAndFinishOnARerun()
        {
            When.A<DaoRepository>("re-keys two stale rows while a validator refuses the second, then again without it",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(KeyedThing));
                        foreach ((string name, ulong staleKey) in new[] { ("alpha", 201UL), ("beta", 202UL) })
                        {
                            KeyedThing saved = repository.Save(new KeyedThing { Name = name });
                            KeyedThing stale = repository.Retrieve<KeyedThing>(saved.Uuid)!;
                            stale.Key = staleKey;
                            stale.CompositeKey = $"old key {staleKey}";
                            repository.Save(stale);
                        }

                        repository.DataValidator = row => new DataValidationResult
                        {
                            Success = (row as KeyedThing)?.Name != "beta",
                            Message = "beta is refused for this test",
                        };
                        int savedBeforeFailure = -1;
                        string error = string.Empty;
                        try
                        {
                            CompositeKeyMigration.Rekey<KeyedThing>(repository);
                        }
                        catch (CompositeKeyMigrationException ex)
                        {
                            savedBeforeFailure = ex.SavedBeforeFailure;
                            error = ex.Message;
                        }

                        DaoRepository fresh = NewRepositoryOver(repository.Database);
                        fresh.AddType(typeof(KeyedThing));
                        bool alphaRekeyed = fresh.LoadByKey<KeyedThing>(new KeyedThing { Name = "alpha" }.Key) is not null;
                        bool betaStillStale = fresh.LoadByKey<KeyedThing>(new KeyedThing { Name = "beta" }.Key) is null;

                        repository.DataValidator = _ => new DataValidationResult { Success = true };
                        int rerun = CompositeKeyMigration.Rekey<KeyedThing>(repository);
                        bool betaRekeyed = fresh.LoadByKey<KeyedThing>(new KeyedThing { Name = "beta" }.Key) is not null;
                        return new PartialSaveOutcome(savedBeforeFailure, error, alphaRekeyed, betaStillStale, rerun, betaRekeyed);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<PartialSaveOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"Rekey throws after re-keying one row ({outcome.SavedBeforeFailure}: {outcome.Error})",
                        outcome.SavedBeforeFailure == 1 && outcome.Error.Contains("after re-keying 1 row") && outcome.Error.Contains("saving row"));
                    because.ItsTrue("the first row is re-keyed", outcome.AlphaRekeyed);
                    because.ItsTrue("the second is still stale", outcome.BetaStillStale);
                    because.ItsTrue($"a rerun re-keys just the second ({outcome.Rerun})", outcome.Rerun == 1 && outcome.BetaRekeyed);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RekeyThroughAPinnedDaoAssembly()
        {
            When.A<DaoRepository>("re-keys a stale row through a second repository pinned to the first one's generated DAO assembly",
                NewSqliteRepository,
                generating =>
                {
                    try
                    {
                        generating.AddType(typeof(KeyedThing));
                        KeyedThing saved = generating.Save(new KeyedThing { Name = "pinned", Note = "kept" });
                        KeyedThing stale = generating.Retrieve<KeyedThing>(saved.Uuid)!;
                        stale.Key = 7;
                        stale.CompositeKey = "a key from the old encoding";
                        generating.Save(stale);
                        Assembly daoAssembly = generating.EnsureDaoAssemblyAndSchema();

                        DaoRepository pinned = NewRepositoryOver(generating.Database);
                        pinned.DaoAssembly = daoAssembly;
                        pinned.AddType(typeof(KeyedThing));
                        int firstRun = CompositeKeyMigration.Rekey<KeyedThing>(pinned);
                        int secondRun = CompositeKeyMigration.Rekey<KeyedThing>(pinned);
                        KeyedThing? loaded = pinned.LoadByKey<KeyedThing>(new KeyedThing { Name = "pinned" }.Key);
                        return new PinnedRekeyOutcome(pinned.DaoAssembly == daoAssembly, firstRun, secondRun, loaded?.Uuid == saved.Uuid, loaded?.Note,
                            pinned.LastException?.Message ?? generating.LastException?.Message);
                    }
                    finally
                    {
                        Cleanup(generating);
                    }
                })
                .TheTest
                .ShouldPass<PinnedRekeyOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"neither repository raised an exception ({outcome.LastException})", outcome.LastException is null);
                    because.ItsTrue("the second repository kept the pinned assembly", outcome.StillPinned);
                    because.ItsTrue($"the first run re-keys the one row ({outcome.FirstRun})", outcome.FirstRun == 1);
                    because.ItsTrue($"a second run changes nothing ({outcome.SecondRun})", outcome.SecondRun == 0);
                    because.ItsTrue($"LoadByKey then finds it with its values ({outcome.Note})", outcome.SameUuid && outcome.Note == "kept");
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static readonly DateTime FirstCreated = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime FirstDeleted = new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

        private static DaoRepository NewSqliteRepository()
        {
            string directory = Path.Combine(Path.GetTempPath(), "bam_data_repositories_tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(directory);
            return NewRepositoryOver(new SQLiteDatabase(directory, "KeyedAuditRepoData"));
        }

        private static DaoRepository NewRepositoryOver(IDatabase database)
        {
            ServiceRegistry registry = new ServiceRegistry()
                .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
                .For<ISchemaProvider>().Use<SchemaProvider>()
                .For<IDaoGenerator>().Use<DaoGenerator>()
                .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
            DaoRepository repository = registry.Get<DaoRepository>();
            repository.Database = database;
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

        private sealed record PartialSaveOutcome(int SavedBeforeFailure, string Error, bool AlphaRekeyed, bool BetaStillStale, int Rerun, bool BetaRekeyed);

        private sealed record CollisionOutcome(string Error, string FirstUuid, string SecondUuid, ulong? FirstKey, ulong? SecondKey, string? FirstCompositeKey, int Rows);

        private sealed record DateRekeyOutcome(int FirstRun, int SecondRun, bool Found, string? LastException);

        private sealed record PinnedRekeyOutcome(bool StillPinned, int FirstRun, int SecondRun, bool SameUuid, string? Note, string? LastException);

        private sealed record RekeyOutcome(bool InvisibleBefore, int FirstRun, int SecondRun, bool SameUuid, string? Note, string? CreatedBy, DateTime? Created, bool CompositeKeyCurrent, int Rows, string? LastException);

        private sealed record SqliteOutcome(int Rows, string? Note, bool SameUuid, string? CreatedBy, bool MissingIsNull, string? LastException);

        private sealed record KeyOutcome(string[] DeclaredProperties, bool SameKey, bool SameCompositeKey, bool DifferentKey, string[] UnkeyedProperties, bool UnkeyedDistinct,
            bool SameKeyEqual, bool DifferentKeyNotEqual, bool UnkeyedNotEqual);

        private sealed record LoadOutcome(string SavedUuid, string? ByRepositoryUuid, string? ByInstanceNote, string ProbeUuid, bool ProbeCuidMatches, bool MissingIsNull);

        private sealed record UpsertOutcome(int Rows, string? Note, bool KeepsId, bool KeepsUuid, bool KeepsCuid, DateTime? Created, string? CreatedBy, DateTime? Deleted);
    }

    /// <summary>
    /// A keyed type for the tests: identified by <see cref="Name"/> alone.
    /// </summary>
    public class KeyedThing : KeyedAuditRepoData
    {
        [CompositeKey]
        public string Name { get; set; } = null!;

        public string? Note { get; set; }
    }

    /// <summary>
    /// A keyed type that declares no key of its own, as several bam.protocol types do.
    /// </summary>
    public class UnkeyedThing : KeyedAuditRepoData
    {
        public string? Note { get; set; }
    }

    /// <summary>
    /// A keyed type identified by a decimal alone.
    /// </summary>
    public class AmountKeyedThing : KeyedAuditRepoData
    {
        [CompositeKey]
        public decimal Amount { get; set; }
    }
}
