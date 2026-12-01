using Bam.Data.Schema;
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

        private static TypeToDaoGenerator NewGenerator()
        {
            return new TypeToDaoGenerator(new SchemaProvider(), new DaoGenerator(new HandlebarsCSharpDaoCodeWriter()));
        }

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
}
