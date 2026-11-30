using Bam.DependencyInjection;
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
                    KeyedThing first = new KeyedThing { Name = "alpha", Note = "first" }.SaveByKey<KeyedThing>(repository)!;
                    KeyedThing second = new KeyedThing { Name = "alpha", Note = "second" }.SaveByKey<KeyedThing>(repository)!;
                    KeyedThing stored = repository.RetrieveAll<KeyedThing>().Single();
                    return new UpsertOutcome(repository.CountOf<KeyedThing>(), stored.Note, stored.Id == first.Id, second.Uuid == first.Uuid, second.Cuid == first.Cuid);
                })
                .TheTest
                .ShouldPass<UpsertOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"one row is stored, not two ({outcome.Rows})", outcome.Rows == 1);
                    because.ItsTrue($"it carries the second save's values ({outcome.Note})", outcome.Note == "second");
                    because.ItsTrue("it keeps the first save's id", outcome.KeepsId);
                    because.ItsTrue("and its uuid and cuid", outcome.KeepsUuid && outcome.KeepsCuid);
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
                        unkeyedOne.Key != unkeyedTwo.Key);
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
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private sealed record KeyOutcome(string[] DeclaredProperties, bool SameKey, bool SameCompositeKey, bool DifferentKey, string[] UnkeyedProperties, bool UnkeyedDistinct);

        private sealed record LoadOutcome(string SavedUuid, string? ByRepositoryUuid, string? ByInstanceNote, string ProbeUuid, bool ProbeCuidMatches, bool MissingIsNull);

        private sealed record UpsertOutcome(int Rows, string? Note, bool KeepsId, bool KeepsUuid, bool KeepsCuid);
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
}
