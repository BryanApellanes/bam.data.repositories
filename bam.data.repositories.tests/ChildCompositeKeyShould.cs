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
    /// bam.data.repositories#47: a child saved through its parent's collection is stored with the composite key of its
    /// real parent, and an unassigned <see cref="CompositeKeyAuditRepoData.CompositeKey"/> follows its key properties.
    /// </summary>
    [UnitTestMenu("Child composite key should", Selector = "ccks")]
    public class ChildCompositeKeyShould : UnitTestMenuContainer
    {
        [UnitTest]
        public void StoreEachChildWithItsParentsKey()
        {
            When.A<DaoRepository>("saves two parents that each hold a child labelled theme on SQLite, then reads the stored child keys",
                NewSqliteRepository,
                repository =>
                {
                    try
                    {
                        repository.AddType(typeof(KeyedParent));
                        repository.AddType(typeof(KeyedChild));
                        KeyedParent first = new KeyedParent { Name = "first" };
                        first.Children.Add(new KeyedChild { Label = "theme", Value = "dark" });
                        KeyedParent second = new KeyedParent { Name = "second" };
                        second.Children.Add(new KeyedChild { Label = "theme", Value = "dark" });
                        first = repository.Save(first);
                        second = repository.Save(second);

                        DataTable rows = ((SQLiteDatabase)repository.Database).GetDataTableFromReader(
                            "SELECT KeyedParentId, CompositeKey, CompositeKeyId FROM KeyedChild ORDER BY KeyedParentId", Array.Empty<DbParameter>());
                        StoredChildKey[] stored = rows.Rows.Cast<DataRow>()
                            .Select(row => new StoredChildKey(
                                Convert.ToUInt64(row["KeyedParentId"]),
                                Convert.ToString(row["CompositeKey"]) ?? string.Empty,
                                // A ulong column is stored as a long offset by long.MinValue (Dao.MapUlongToLong).
                                Dao.MapLongToUlong(Convert.ToInt64(row["CompositeKeyId"]))))
                            .ToArray();
                        KeyedChild expectedFirst = new KeyedChild { KeyedParentId = first.Id, Label = "theme" };
                        KeyedChild expectedSecond = new KeyedChild { KeyedParentId = second.Id, Label = "theme" };
                        return new StoredOutcome(
                            stored,
                            new StoredChildKey(first.Id, expectedFirst.CompositeKey, expectedFirst.CompositeKeyId),
                            new StoredChildKey(second.Id, expectedSecond.CompositeKey, expectedSecond.CompositeKeyId),
                            repository.LastException?.Message);
                    }
                    finally
                    {
                        Cleanup(repository);
                    }
                })
                .TheTest
                .ShouldPass<StoredOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repository raised no exception ({outcome.LastException})", outcome.LastException is null);
                    because.ItsTrue($"two child rows are stored ({outcome.Stored.Length})", outcome.Stored.Length == 2);
                    if (outcome.Stored.Length == 2)
                    {
                        because.ItsTrue($"the first child's stored keys are its parent's ({outcome.Stored[0]} vs {outcome.ExpectedFirst})", outcome.Stored[0] == outcome.ExpectedFirst);
                        because.ItsTrue($"so are the second's ({outcome.Stored[1]} vs {outcome.ExpectedSecond})", outcome.Stored[1] == outcome.ExpectedSecond);
                        because.ItsTrue("the two children's stored keys differ",
                            outcome.Stored[0].CompositeKey != outcome.Stored[1].CompositeKey && outcome.Stored[0].CompositeKeyId != outcome.Stored[1].CompositeKeyId);
                    }
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void FollowAKeyPropertyUntilAKeyIsAssigned()
        {
            When.A<KeyedChild>("reads its composite key, changes its parent, reads it again, then is assigned a key",
                () => new KeyedChild { KeyedParentId = 1, Label = "theme" },
                child =>
                {
                    string before = child.CompositeKey;
                    child.KeyedParentId = 2;
                    string after = child.CompositeKey;
                    string expected = new KeyedChild { KeyedParentId = 2, Label = "theme" }.CompositeKey;
                    child.CompositeKey = "a stored key";
                    child.KeyedParentId = 3;
                    return new FollowOutcome(before, after, expected, child.CompositeKey);
                })
                .TheTest
                .ShouldPass<FollowOutcome>((because, outcome) =>
                {
                    because.ItsTrue("the key changes when its parent does", outcome.Before != outcome.After);
                    because.ItsTrue("to the key the new parent gives", outcome.After == outcome.Expected);
                    because.ItsTrue($"an assigned key is kept ({outcome.Assigned})", outcome.Assigned == "a stored key");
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
            repository.Database = new SQLiteDatabase(directory, "ChildCompositeKey");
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

        private sealed record StoredChildKey(ulong ParentId, string CompositeKey, ulong CompositeKeyId);

        private sealed record StoredOutcome(StoredChildKey[] Stored, StoredChildKey ExpectedFirst, StoredChildKey ExpectedSecond, string? LastException);

        private sealed record FollowOutcome(string Before, string After, string Expected, string Assigned);
    }

    /// <summary>A parent whose children are keyed by parent and label, for <see cref="ChildCompositeKeyShould"/>.</summary>
    public class KeyedParent : CompositeKeyAuditRepoData
    {
        public KeyedParent()
        {
            Children = new List<KeyedChild>();
        }

        [CompositeKey]
        public string Name { get; set; } = null!;

        public virtual List<KeyedChild> Children { get; set; }
    }

    /// <summary>A child keyed by its parent and its label, for <see cref="ChildCompositeKeyShould"/>.</summary>
    public class KeyedChild : CompositeKeyAuditRepoData
    {
        [CompositeKey]
        public virtual ulong KeyedParentId { get; set; }

        public virtual KeyedParent? KeyedParent { get; set; }

        [CompositeKey]
        public string Label { get; set; } = null!;

        public string Value { get; set; } = null!;
    }
}
