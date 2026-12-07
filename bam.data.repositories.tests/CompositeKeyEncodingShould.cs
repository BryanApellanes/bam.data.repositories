using System.Globalization;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#22: the composite key's hash input encodes each value unambiguously, so distinct value
    /// tuples get distinct keys.
    /// </summary>
    [UnitTestMenu("Composite key encoding should", Selector = "cke")]
    public class CompositeKeyEncodingShould : UnitTestMenuContainer
    {
        public CompositeKeyEncodingShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void KeepADelimiterInsideAValueFromShiftingTheKey()
        {
            When.A<CompositeKeyEncodingShould>("keys two tuples that differ only in where a CRLF falls",
                () => this,
                _ => new PairOutcome(
                    new PairKeyedThing { First = "a\r\nb", Second = "c" },
                    new PairKeyedThing { First = "a", Second = "b\r\nc" }))
                .TheTest
                .ShouldPass<PairOutcome>((because, outcome) =>
                {
                    because.ItsTrue("the ulong keys differ", outcome.Left.Key != outcome.Right.Key);
                    because.ItsTrue("the string keys differ", outcome.Left.CompositeKey != outcome.Right.CompositeKey);
                    because.ItsTrue("the int hashes differ", outcome.Left.GetIntKeyHash() != outcome.Right.GetIntKeyHash());
                    because.ItsTrue("and the instances aren't equal", !outcome.Left.Equals(outcome.Right));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void TellNullFromEmpty()
        {
            When.A<CompositeKeyEncodingShould>("keys a null value and an empty one",
                () => this,
                _ => new PairOutcome(
                    new PairKeyedThing { First = null, Second = "x" },
                    new PairKeyedThing { First = string.Empty, Second = "x" }))
                .TheTest
                .ShouldPass<PairOutcome>((because, outcome) =>
                {
                    because.ItsTrue("the ulong keys differ", outcome.Left.Key != outcome.Right.Key);
                    because.ItsTrue("the string keys differ", outcome.Left.CompositeKey != outcome.Right.CompositeKey);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void TellATildeValueFromNull()
        {
            When.A<CompositeKeyEncodingShould>("keys a value of \"~\" and a null",
                () => this,
                _ => new PairOutcome(
                    new PairKeyedThing { First = "~", Second = "x" },
                    new PairKeyedThing { First = null, Second = "x" }))
                .TheTest
                .ShouldPass<PairOutcome>((because, outcome) => because.ItsTrue("the keys differ", outcome.Left.Key != outcome.Right.Key))
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void GiveEqualTuplesTheSameKey()
        {
            When.A<CompositeKeyEncodingShould>("keys two instances with the same values",
                () => this,
                _ => new PairOutcome(
                    new PairKeyedThing { First = "a\r\nb", Second = null, Note = "one" },
                    new PairKeyedThing { First = "a\r\nb", Second = null, Note = "two" }))
                .TheTest
                .ShouldPass<PairOutcome>((because, outcome) =>
                {
                    because.ItsTrue("the ulong keys match", outcome.Left.Key == outcome.Right.Key);
                    because.ItsTrue("the string keys match", outcome.Left.CompositeKey == outcome.Right.CompositeKey);
                    because.ItsTrue("a non-key property doesn't change the key", outcome.Left.Equals(outcome.Right));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void KeyTheSameWhateverTheCulture()
        {
            When.A<CompositeKeyEncodingShould>("keys a decimal and a date under two cultures",
                () => this,
                _ =>
                {
                    CultureInfo original = CultureInfo.CurrentCulture;
                    try
                    {
                        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
                        ulong english = new DatedKeyedThing { Amount = 1.5m, When = WhenItHappened }.Key;
                        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                        ulong german = new DatedKeyedThing { Amount = 1.5m, When = WhenItHappened }.Key;
                        ulong otherTick = new DatedKeyedThing { Amount = 1.5m, When = WhenItHappened.AddTicks(1) }.Key;
                        return new CultureOutcome(english, german, otherTick);
                    }
                    finally
                    {
                        CultureInfo.CurrentCulture = original;
                    }
                })
                .TheTest
                .ShouldPass<CultureOutcome>((because, outcome) =>
                {
                    because.ItsTrue("the key doesn't depend on the current culture", outcome.English == outcome.German);
                    because.ItsTrue("a date one tick later keys differently", outcome.English != outcome.OneTickLater);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static readonly DateTime WhenItHappened = new DateTime(2026, 12, 7, 18, 30, 0, 123, DateTimeKind.Utc);

        private sealed record PairOutcome(PairKeyedThing Left, PairKeyedThing Right);

        private sealed record CultureOutcome(ulong English, ulong German, ulong OneTickLater);
    }

    public class PairKeyedThing : KeyedAuditRepoData
    {
        [CompositeKey]
        public string? First { get; set; }

        [CompositeKey]
        public string? Second { get; set; }

        public string? Note { get; set; }
    }

    public class DatedKeyedThing : KeyedAuditRepoData
    {
        [CompositeKey]
        public decimal Amount { get; set; }

        [CompositeKey]
        public DateTime When { get; set; }
    }
}
