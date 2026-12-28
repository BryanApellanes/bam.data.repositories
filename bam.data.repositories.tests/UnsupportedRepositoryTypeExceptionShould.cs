using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// The message names the rule a caching repository applies to its source (bamtk#587): it implements
    /// <see cref="IQueryFilterable"/> and is not a caching repository itself.
    /// </summary>
    [UnitTestMenu("UnsupportedRepositoryTypeException Should", Selector = "urte")]
    public class UnsupportedRepositoryTypeExceptionShould : UnitTestMenuContainer
    {
        public UnsupportedRepositoryTypeExceptionShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void DescribeTheQueryFilterableRule()
        {
            When.A<UnsupportedRepositoryTypeException>("is built for a source repository type",
                () => new UnsupportedRepositoryTypeException(typeof(MemoryRepository)),
                exception => new MessageOutcome(exception.Message))
                .TheTest
                .ShouldPass<MessageOutcome>((because, outcome) =>
                {
                    because.ItsTrue("the message names IQueryFilterable", outcome.Message.Contains(nameof(IQueryFilterable), StringComparison.Ordinal));
                    because.ItsTrue("the message says a caching repository is not accepted", outcome.Message.Contains("not itself a caching repository", StringComparison.Ordinal));
                    because.ItsTrue("the message names the refused type", outcome.Message.EndsWith(nameof(MemoryRepository), StringComparison.Ordinal));
                    because.ItsTrue("the message no longer says only DaoRepositories are accepted", !outcome.Message.Contains("DaoRepositories", StringComparison.Ordinal));
                })
                .SoBeHappy()
                .UnlessItFailed();
        }

        private sealed record MessageOutcome(string Message);
    }
}
