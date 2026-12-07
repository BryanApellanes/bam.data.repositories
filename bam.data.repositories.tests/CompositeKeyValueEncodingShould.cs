using System.Reflection;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// bam.data.repositories#22 (bam.data.repositories#43 review): equal values key alike, whatever form they take, and
    /// values that can't be keyed unambiguously are refused.
    /// </summary>
    [UnitTestMenu("Composite key value encoding should", Selector = "ckv")]
    public class CompositeKeyValueEncodingShould : UnitTestMenuContainer
    {
        public CompositeKeyValueEncodingShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void KeyEqualValuesAlike()
        {
            When.A<CompositeKeyValueEncodingShould>("keys equal dates, instants and decimals written differently",
                () => this,
                _ =>
                {
                    DateTime unspecified = DateTime.SpecifyKind(WhenItHappened, DateTimeKind.Unspecified);
                    DateTime local = DateTime.SpecifyKind(WhenItHappened, DateTimeKind.Local);
                    DateTimeOffset utcInstant = new DateTimeOffset(WhenItHappened);
                    DateTimeOffset sameInstantElsewhere = utcInstant.ToOffset(TimeSpan.FromHours(-8));
                    return new EqualValuesOutcome(
                        new DatedKeyedThing { Amount = 1.5m, When = WhenItHappened }.Key,
                        new DatedKeyedThing { Amount = 1.5m, When = unspecified }.Key,
                        new DatedKeyedThing { Amount = 1.5m, When = local }.Key,
                        new DatedKeyedThing { Amount = 1.50m, When = WhenItHappened }.Key,
                        new DatedKeyedThing { Amount = 1.51m, When = WhenItHappened }.Key,
                        new OffsetKeyedThing { At = utcInstant }.Key,
                        new OffsetKeyedThing { At = sameInstantElsewhere }.Key,
                        new OffsetKeyedThing { At = utcInstant.AddTicks(1) }.Key);
                })
                .TheTest
                .ShouldPass<EqualValuesOutcome>((because, outcome) =>
                {
                    because.ItsTrue("a DateTime keys the same whether its Kind is Utc or Unspecified", outcome.Utc == outcome.Unspecified);
                    because.ItsTrue("or Local", outcome.Utc == outcome.Local);
                    because.ItsTrue("1.5m and 1.50m key alike", outcome.Utc == outcome.TrailingZero);
                    because.ItsTrue("1.51m keys differently", outcome.Utc != outcome.OtherAmount);
                    because.ItsTrue("the same instant at two offsets keys alike", outcome.Offset == outcome.SameInstantElsewhere);
                    because.ItsTrue("an instant one tick later keys differently", outcome.Offset != outcome.OffsetOneTickLater);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        [UnitTest]
        public void RefuseValuesThatCantBeKeyedUnambiguously()
        {
            When.A<CompositeKeyValueEncodingShould>("keys two different lone surrogates, a value with no text form and a surrogate pair",
                () => this,
                _ => new RefusalOutcome(
                    KeyError(() => new PairKeyedThing { First = "\uD800", Second = "x" }.Key),
                    KeyError(() => new PairKeyedThing { First = "\uDBFF", Second = "x" }.Key),
                    KeyError(() => new OpaqueKeyedThing { Value = new OpaqueValue() }.Key),
                    KeyError(() => new PairKeyedThing { First = "😀", Second = "x" }.Key)))
                .TheTest
                .ShouldPass<RefusalOutcome>((because, outcome) =>
                {
                    because.ItsTrue($"a lone high surrogate is refused, naming the property ({outcome.HighSurrogate})",
                        outcome.HighSurrogate.StartsWith(nameof(ArgumentException)) && outcome.HighSurrogate.Contains("First"));
                    because.ItsTrue($"so is another one ({outcome.OtherSurrogate})", outcome.OtherSurrogate.StartsWith(nameof(ArgumentException)));
                    because.ItsTrue($"a value with no text form is refused ({outcome.Opaque})",
                        outcome.Opaque.StartsWith(nameof(NotSupportedException)) && outcome.Opaque.Contains("Value"));
                    because.ItsTrue($"a well-formed surrogate pair still keys ({outcome.SurrogatePair})", outcome.SurrogatePair == string.Empty);
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private static string KeyError(Func<ulong> key)
        {
            try
            {
                key();
                return string.Empty;
            }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException { InnerException: not null } ? ex.InnerException! : ex;
                return $"{cause.GetType().Name}: {cause.Message}";
            }
        }

        private static readonly DateTime WhenItHappened = new DateTime(2026, 12, 7, 18, 30, 0, 123, DateTimeKind.Utc);

        private sealed record EqualValuesOutcome(ulong Utc, ulong Unspecified, ulong Local, ulong TrailingZero, ulong OtherAmount, ulong Offset,
            ulong SameInstantElsewhere, ulong OffsetOneTickLater);

        private sealed record RefusalOutcome(string HighSurrogate, string OtherSurrogate, string Opaque, string SurrogatePair);
    }

    public class OffsetKeyedThing : KeyedAuditRepoData
    {
        [CompositeKey]
        public DateTimeOffset At { get; set; }
    }

    public class OpaqueKeyedThing : KeyedAuditRepoData
    {
        [CompositeKey]
        public OpaqueValue? Value { get; set; }
    }

    /// <summary>
    /// A key value type that doesn't override <see cref="object.ToString"/>.
    /// </summary>
    public class OpaqueValue
    {
    }
}
