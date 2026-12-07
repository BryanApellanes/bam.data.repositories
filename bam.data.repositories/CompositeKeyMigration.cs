namespace Bam.Data.Repositories
{
    /// <summary>
    /// Re-keys stored composite-keyed rows after a change to how composite keys are computed
    /// (bam.data.repositories#22).
    /// </summary>
    /// <remarks>
    /// Keys aren't recomputed on read: <c>LoadByKey</c>, <c>LoadByCompositeKey</c> and <c>SaveByKey</c> query the
    /// stored <see cref="KeyedAuditRepoData.Key"/>, <see cref="CompositeKeyAuditRepoData.CompositeKeyId"/> and
    /// <see cref="CompositeKeyAuditRepoData.CompositeKey"/> values. A row stored under the old encoding is invisible to
    /// those lookups until it is re-keyed, and a <c>SaveByKey</c> would insert a second copy of it.
    /// </remarks>
    public static class CompositeKeyMigration
    {
        /// <summary>
        /// Recomputes the keys of every stored <typeparamref name="T"/> from its stored key values, and saves each row
        /// whose stored keys differ. Ids, uuids, cuids, <c>Created</c>, <c>CreatedBy</c> and <c>Deleted</c> are kept
        /// (the save sets <c>Modified</c>, as any save does); nothing is deleted. Running it again changes nothing,
        /// provided the stored key values read back as they were written (see the remarks on dates).
        /// </summary>
        /// <remarks>
        /// <para>
        /// It works in two passes. The first computes every row's new keys and saves nothing; it throws a
        /// <see cref="CompositeKeyMigrationException"/>, naming the rows, if any row can't be keyed (a value the
        /// encoding refuses) or if two rows would end up with the same key. The current encoding keys equal values
        /// alike, so rows that differed only in a date's <see cref="DateTime.Kind"/> or a decimal's trailing zeros had
        /// distinct keys before and collide now; which one to keep is the caller's decision, not the migration's.
        /// Only when every row keys cleanly and uniquely does the second pass save the changed ones.
        /// </para>
        /// <para>
        /// A date key value is keyed on its ticks, so it must read back from the store at the precision it was keyed
        /// with. A store that rounds it (PostgreSQL <c>timestamp</c> keeps microseconds; SQL Server <c>datetime</c>
        /// keeps about 3 ms) changes the key of a value written with finer precision, and a later run re-keys that row
        /// again. Truncate date key values to the store's precision before saving them.
        /// </para>
        /// <para>
        /// Run it while nothing else writes <typeparamref name="T"/>: it reads every row, then saves, so a concurrent
        /// <c>SaveByKey</c> can still insert a duplicate. It holds every row in memory
        /// (<see cref="Repository.RetrieveAll(Type)"/>); paging waits on bam.data.repositories#41.
        /// </para>
        /// </remarks>
        /// <typeparam name="T">The composite-keyed type to re-key.</typeparam>
        /// <param name="repository">The repository holding the rows.</param>
        /// <returns>The number of rows re-keyed.</returns>
        /// <exception cref="CompositeKeyMigrationException">A row can't be keyed, or two rows would share a key, and
        /// nothing has been saved (<see cref="CompositeKeyMigrationException.SavedBeforeFailure"/> is 0); or a save
        /// failed partway through the second pass, after <see cref="CompositeKeyMigrationException.SavedBeforeFailure"/>
        /// rows were re-keyed. Either way a rerun is safe: rows already re-keyed are left alone.</exception>
        public static int Rekey<T>(Repository repository) where T : CompositeKeyAuditRepoData, new()
        {
            Args.ThrowIfNull(repository, nameof(repository));
            // A full read is the point here, so this skips RetrieveAll<T>'s full-scan warning, which DaoRepository
            // throws by default (WarningsAsErrors).
            List<T> rows = repository.RetrieveAll(typeof(T)).CopyAs<T>().ToList();

            List<(T Row, ComputedKeys Keys)> changed = new List<(T Row, ComputedKeys Keys)>();
            List<string> problems = new List<string>();
            Dictionary<string, List<string>> rowsByKey = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (T row in rows)
            {
                try
                {
                    // Compute only: nothing is set on the row until every row has keyed cleanly, so a refused run leaves
                    // no new keys behind, not even on instances the repository may hold in memory.
                    ComputedKeys keys = ComputeKeys(row);
                    if (keys.Differ(row))
                    {
                        changed.Add((row, keys));
                    }
                    string key = keys.CompositeKey;
                    if (!rowsByKey.TryGetValue(key, out List<string>? holders))
                    {
                        holders = new List<string>();
                        rowsByKey.Add(key, holders);
                    }
                    holders.Add(Describe(row));
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
                {
                    problems.Add($"{Describe(row)} can't be keyed: {ex.Message}");
                }
            }
            foreach (KeyValuePair<string, List<string>> shared in rowsByKey.Where(entry => entry.Value.Count > 1))
            {
                problems.Add($"{string.Join(", ", shared.Value)} would share the key {shared.Key}");
            }
            if (problems.Count > 0)
            {
                throw new CompositeKeyMigrationException(typeof(T), problems);
            }

            int saved = 0;
            foreach ((T row, ComputedKeys keys) in changed)
            {
                keys.ApplyTo(row);
                if (repository.Save<T>(row) is null)
                {
                    string cause = repository.LastException?.Message ?? "the repository returned no row (a failed validation or update)";
                    throw new CompositeKeyMigrationException(typeof(T), new[] { $"saving {Describe(row)} failed: {cause}" }, saved);
                }
                saved++;
            }
            return saved;
        }

        private static string Describe(CompositeKeyAuditRepoData row) => $"row {row.Id} ({row.Uuid})";

        /// <summary>
        /// Sets the instance's stored keys to the values the current encoding gives.
        /// </summary>
        /// <param name="instance">The instance to re-key.</param>
        /// <returns>True if any stored key changed.</returns>
        internal static bool Rekey(CompositeKeyAuditRepoData instance)
        {
            ComputedKeys keys = ComputeKeys(instance);
            bool changed = keys.Differ(instance);
            keys.ApplyTo(instance);
            return changed;
        }

        private static ComputedKeys ComputeKeys(CompositeKeyAuditRepoData instance)
            => new ComputedKeys(instance.GetULongKeyHash(), instance.GetCompositeKeyString(instance.CompositeKeyAlgorithm));

        /// <summary>
        /// The keys the current encoding gives a row.
        /// </summary>
        /// <remarks>
        /// <c>CompositeKeyId</c> isn't carried: its getter recomputes whenever the stored value differs, so it always
        /// reads current, and a save writes that computed value. The stored <c>Key</c> (keyed types) and
        /// <c>CompositeKey</c> are what tell a stale row apart; both come from the same encoding as <c>CompositeKeyId</c>.
        /// </remarks>
        private sealed record ComputedKeys(ulong Key, string CompositeKey)
        {
            public bool Differ(CompositeKeyAuditRepoData instance)
                => (instance is KeyedAuditRepoData keyed && keyed.Key != Key) || instance.CompositeKey != CompositeKey;

            public void ApplyTo(CompositeKeyAuditRepoData instance)
            {
                if (instance is KeyedAuditRepoData keyed)
                {
                    keyed.Key = Key;
                }
                instance.CompositeKey = CompositeKey;
            }
        }
    }
}
