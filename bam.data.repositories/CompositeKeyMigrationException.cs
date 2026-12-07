namespace Bam.Data.Repositories
{
    /// <summary>
    /// Thrown by <see cref="CompositeKeyMigration.Rekey{T}"/>: before it saves anything, when a stored row can't be
    /// keyed under the current encoding or two rows would end up with the same key; or when a save fails partway
    /// through, after <see cref="SavedBeforeFailure"/> rows were re-keyed.
    /// </summary>
    public class CompositeKeyMigrationException : InvalidOperationException
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="CompositeKeyMigrationException"/> class.
        /// </summary>
        /// <param name="type">The type being re-keyed.</param>
        /// <param name="problems">One line per problem, naming the rows involved.</param>
        public CompositeKeyMigrationException(Type type, IReadOnlyList<string> problems)
            : this(type, problems, 0, $"Re-keying {type.Name} stopped before saving anything: {string.Join("; ", problems)}. Resolve these rows (merge or delete the duplicates, fix the values), then run it again.")
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="CompositeKeyMigrationException"/> class for a save that failed
        /// after <paramref name="savedBeforeFailure"/> rows were re-keyed.
        /// </summary>
        /// <param name="type">The type being re-keyed.</param>
        /// <param name="problems">One line per problem, naming the rows involved.</param>
        /// <param name="savedBeforeFailure">How many rows were re-keyed before the failure.</param>
        public CompositeKeyMigrationException(Type type, IReadOnlyList<string> problems, int savedBeforeFailure)
            : this(type, problems, savedBeforeFailure, $"Re-keying {type.Name} stopped after re-keying {savedBeforeFailure} row(s): {string.Join("; ", problems)}. Fix the cause and run it again; rows already re-keyed are left alone.")
        {
        }

        private CompositeKeyMigrationException(Type type, IReadOnlyList<string> problems, int savedBeforeFailure, string message)
            : base(message)
        {
            Type = type;
            Problems = problems;
            SavedBeforeFailure = savedBeforeFailure;
        }

        /// <summary>
        /// Gets how many rows were re-keyed before the failure: 0 when the migration refused before saving anything.
        /// </summary>
        public int SavedBeforeFailure { get; }

        /// <summary>
        /// Gets the type being re-keyed.
        /// </summary>
        public Type Type { get; }

        /// <summary>
        /// Gets one line per problem, naming the rows involved.
        /// </summary>
        public IReadOnlyList<string> Problems { get; }
    }
}
