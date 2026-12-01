using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#25: a derived schema name follows the registered types, so a name read before any type was
    /// added (as DaoRepository's constructor does) doesn't make unrelated repositories share one DAO assembly.
    /// </summary>
    [UnitTestMenu("TypeToDaoGenerator schema name Should", Selector = "tdsn")]
    public class TypeToDaoGeneratorSchemaNameShould : UnitTestMenuContainer
    {
        public TypeToDaoGeneratorSchemaNameShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void FollowTheRegisteredTypesUnlessSetExplicitly()
        {
            When.A<TypeToDaoGenerator>("reads the schema name before and after adding types, and with an explicit name",
                () => NewGenerator(),
                generator =>
                {
                    string empty = generator.SchemaName;
                    generator.AddType(typeof(SchemaNameThingA));
                    string withA = generator.SchemaName;
                    string withAAgain = generator.SchemaName;

                    TypeToDaoGenerator other = NewGenerator();
                    string otherEmpty = other.SchemaName;
                    other.AddType(typeof(SchemaNameThingB));
                    string withB = other.SchemaName;

                    TypeToDaoGenerator named = NewGenerator();
                    named.SchemaName = "ExplicitSchema";
                    named.AddType(typeof(SchemaNameThingA));
                    return new SchemaNameOutcome(empty, withA, withAAgain, otherEmpty, withB, named.SchemaName);
                })
                .TheTest
                .ShouldPass<SchemaNameOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"adding a type changes a name read while the set was empty ({outcome.Empty} -> {outcome.WithA})", outcome.WithA != outcome.Empty);
                    because.ItsTrue("the derived name is stable once types are added", outcome.WithA == outcome.WithAAgain);
                    because.ItsTrue("two empty generators read the same name", outcome.Empty == outcome.OtherEmpty);
                    because.ItsTrue($"different type sets get different names ({outcome.WithA} vs {outcome.WithB})", outcome.WithA != outcome.WithB);
                    because.ItsTrue($"an explicit name is kept when types are added ({outcome.Named})", outcome.Named == "ExplicitSchema");
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RebuildTheCachedSchemaDefinitionWhenTheNameChanges()
        {
            When.A<TypeToDaoGenerator>("reads the schema definition, adds a type, and reads it again; then sets a name and reads it again",
                () => NewGenerator(),
                generator =>
                {
                    generator.AddType(typeof(SchemaNameThingA));
                    string firstDefinition = generator.DaoSchemaDefinitionCreateResult.DaoSchemaDefinition.Name;
                    generator.AddType(typeof(SchemaNameThingB));
                    string grownName = generator.SchemaName;
                    string grownDefinition = generator.DaoSchemaDefinitionCreateResult.DaoSchemaDefinition.Name;
                    generator.SchemaName = "RenamedSchema";
                    string renamedDefinition = generator.DaoSchemaDefinitionCreateResult.DaoSchemaDefinition.Name;
                    return new DefinitionOutcome(firstDefinition, grownName, grownDefinition, renamedDefinition);
                })
                .TheTest
                .ShouldPass<DefinitionOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"after a type is added, the definition is rebuilt under the new name ({outcome.GrownDefinition} == {outcome.GrownName})", outcome.GrownDefinition == outcome.GrownName);
                    because.ItsTrue($"which differs from the one-type definition ({outcome.FirstDefinition})", outcome.FirstDefinition != outcome.GrownDefinition);
                    because.ItsTrue($"setting a name rebuilds it too ({outcome.RenamedDefinition})", outcome.RenamedDefinition == "RenamedSchema");
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void LetTwoRepositoriesWithDifferentTypesBothStoreInOneProcess()
        {
            When.A<DaoRepository>("creates with one repository, then with a second that registers a type no other repository has",
                () => NewSqliteRepository("first"),
                first =>
                {
                    DaoRepository second = NewSqliteRepository("second");
                    first.AddType(typeof(SchemaNameThingA));
                    SchemaNameThingA? a = first.Create(new SchemaNameThingA { Name = "a" });
                    second.AddType(typeof(SchemaNameThingC));
                    SchemaNameThingC? c = second.Create(new SchemaNameThingC { Label = "c" });
                    return new TwoRepositoriesOutcome(first.SchemaName, second.SchemaName, a?.Id ?? 0, c?.Id ?? 0, second.LastException?.Message);
                })
                .TheTest
                .ShouldPass<TwoRepositoriesOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"the repositories have different schema names ({outcome.FirstName} vs {outcome.SecondName})", outcome.FirstName != outcome.SecondName);
                    because.ItsTrue($"the first stored its row ({outcome.FirstId})", outcome.FirstId > 0);
                    because.ItsTrue($"the second stored its row, so it got a DAO assembly of its own ({outcome.SecondId}): {outcome.SecondError}", outcome.SecondId > 0);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static DaoRepository NewSqliteRepository(string name)
        {
            ServiceRegistry registry = new ServiceRegistry()
                .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
                .For<ISchemaProvider>().Use<SchemaProvider>()
                .For<IDaoGenerator>().Use<DaoGenerator>()
                .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
            string directory = Path.Combine(Path.GetTempPath(), "bam_data_repositories_tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(directory);
            DaoRepository repository = registry.Get<DaoRepository>();
            repository.Database = new SQLiteDatabase(directory, name);
            return repository;
        }

        private static TypeToDaoGenerator NewGenerator()
        {
            return new TypeToDaoGenerator(new SchemaProvider(), new DaoGenerator(new HandlebarsCSharpDaoCodeWriter()));
        }

        private sealed record DefinitionOutcome(string FirstDefinition, string GrownName, string GrownDefinition, string RenamedDefinition);

        private sealed record TwoRepositoriesOutcome(string FirstName, string SecondName, ulong FirstId, ulong SecondId, string? SecondError);

        private sealed record SchemaNameOutcome(string Empty, string WithA, string WithAAgain, string OtherEmpty, string WithB, string Named);
    }

    public class SchemaNameThingA
    {
        public ulong Id { get; set; }

        public string Name { get; set; } = null!;
    }

    public class SchemaNameThingB
    {
        public ulong Id { get; set; }

        public string Title { get; set; } = null!;
    }

    public class SchemaNameThingC
    {
        public ulong Id { get; set; }

        public string Label { get; set; } = null!;
    }
}
