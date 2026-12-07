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
        /// (the save sets <c>Modified</c>, as any save does); nothing is deleted. Running it again changes nothing.
        /// </summary>
        /// <remarks>
        /// Run it while nothing else writes <typeparamref name="T"/>: it reads every row, then saves, so a concurrent
        /// <c>SaveByKey</c> can still insert a duplicate. It holds every row in memory
        /// (<see cref="Repository.RetrieveAll(Type)"/>); paging waits on bam.data.repositories#41.
        /// </remarks>
        /// <typeparam name="T">The composite-keyed type to re-key.</typeparam>
        /// <param name="repository">The repository holding the rows.</param>
        /// <returns>The number of rows re-keyed.</returns>
        public static int Rekey<T>(Repository repository) where T : CompositeKeyAuditRepoData, new()
        {
            Args.ThrowIfNull(repository, nameof(repository));
            int rekeyed = 0;
            // A full read is the point here, so this skips RetrieveAll<T>'s full-scan warning, which DaoRepository
            // throws by default (WarningsAsErrors).
            foreach (T stored in repository.RetrieveAll(typeof(T)).CopyAs<T>().ToList())
            {
                if (Rekey(stored))
                {
                    repository.Save<T>(stored);
                    rekeyed++;
                }
            }
            return rekeyed;
        }

        /// <summary>
        /// Sets the instance's stored keys to the values the current encoding gives.
        /// </summary>
        /// <param name="instance">The instance to re-key.</param>
        /// <returns>True if any stored key changed.</returns>
        internal static bool Rekey(CompositeKeyAuditRepoData instance)
        {
            ulong compositeKeyId = instance.GetULongKeyHash();
            string compositeKey = instance.GetCompositeKeyString(instance.CompositeKeyAlgorithm);
            bool changed = false;

            if (instance is KeyedAuditRepoData keyed && keyed.Key != compositeKeyId)
            {
                keyed.Key = compositeKeyId;
                changed = true;
            }

            // CompositeKeyId isn't compared: its getter recomputes whenever the stored value differs, so it always reads
            // current, and the save below writes that computed value. The stored Key (keyed types) and CompositeKey are
            // what tell a stale row apart; both come from the same encoding as CompositeKeyId.
            if (instance.CompositeKey != compositeKey)
            {
                instance.CompositeKey = compositeKey;
                changed = true;
            }

            return changed;
        }
    }
}
