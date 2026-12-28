namespace Bam.Data.Repositories
{
    /// <summary>
    /// Thrown when a caching repository is asked to pass a query on to a source repository that can't take it: the
    /// source must implement <see cref="IQueryFilterable"/> and must not be a caching repository itself.
    /// </summary>
    public class UnsupportedRepositoryTypeException: Exception
    {
        public UnsupportedRepositoryTypeException(Type unsupportedRepoType) : base($"Queries can only be delegated to a source repository that implements {nameof(IQueryFilterable)} and is not itself a caching repository; the designated SourceRepository is a {unsupportedRepoType.Name}")
        { }
    }
}
