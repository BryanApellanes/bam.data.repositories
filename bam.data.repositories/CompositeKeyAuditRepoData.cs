namespace Bam.Data.Repositories
{
    /// <summary>
    /// The base class to extend for any class whose identity is determined
    /// by multiple properties adorned with CompositeKeyAttribute.
    /// </summary>
    /// <seealso cref="Bam.Data.Repositories.AuditRepoData" />
    /// <seealso cref="Bam.Data.Repositories.IHasKeyHash" />
    [Serializable]
    public abstract class CompositeKeyAuditRepoData : AuditRepoData, IHasKeyHash, IHasKey
    {
        public CompositeKeyAuditRepoData()
        {
            PropertyDelimiter = "\r\n";
            CompositeKeyAlgorithm = HashAlgorithms.SHA256;
        }

        string[]? _compositeKeyProperties;
        public virtual string[] CompositeKeyProperties
        {
            get
            {
                if (_compositeKeyProperties == null)
                {
                    _compositeKeyProperties = CompositeKeyHashProvider.GetCompositeKeyProperties(GetType());
                }
                return _compositeKeyProperties;
            }
            set => _compositeKeyProperties = value;
        }

        public HashAlgorithms CompositeKeyAlgorithm { get; set; }
        
        ulong _keyId;
        public ulong CompositeKeyId
        {
            get
            {
                if (_keyId == 0 || _keyId != GetULongKeyHash())
                {
                    _keyId = GetULongKeyHash();
                }

                return _keyId;
            }
            set => _keyId = value;
        }

        string? _compositeKey;

        /// <summary>
        /// Gets or sets the hash of this instance's composite key properties. A value that was set, such as the stored
        /// key of a loaded row, is kept as set, so <see cref="CompositeKeyMigration"/> can tell a stale row apart. Until
        /// one is set, it is computed from the key properties' current values on every read and never cached, so it
        /// follows a key property that changes after it was first read, such as a foreign key set when the instance is
        /// saved (bam.data.repositories#47).
        /// </summary>
        public string CompositeKey
        {
            get => string.IsNullOrEmpty(_compositeKey) ? GetCompositeKeyString(CompositeKeyAlgorithm) : _compositeKey;
            set => _compositeKey = value;
        }

        public virtual ulong Key()
        {
            return CompositeKeyId;
        }
        
        public bool ExistsIn<T>(IRepository repository, out T? existing) where T: class, new()
        {
            existing = LoadByCompositeKey<T>(repository);
            return existing != null;
        }
        
        public virtual T? LoadByCompositeKey<T>(IRepository repository) where T : class, new()
        {
            return repository.Query<T>(new { CompositeKey }).FirstOrDefault();
        }

        public virtual T? LoadByCompositeKeyId<T>(IRepository repository) where T : class, new()
        {
            return repository.Query<T>(new { CompositeKeyId }).FirstOrDefault();
        }
        
        public virtual string GetCompositeKeyString(HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            if (algorithm == HashAlgorithms.Invalid)
            {
                algorithm = CompositeKeyAlgorithm;
            }

            return CompositeKeyHashProvider.GetStringKeyHash(this, CompositeKeyProperties, algorithm);
        }
        
        public int GetIntKeyHash()
        {
            return CompositeKeyHashProvider.GetIntKeyHash(this, CompositeKeyProperties);
        }

        public long GetLongKeyHash()
        {
            return CompositeKeyHashProvider.GetLongKeyHash(this, CompositeKeyProperties);
        }

        public ulong GetULongKeyHash()
        {
            return CompositeKeyHashProvider.GetULongKeyHash(this, CompositeKeyProperties);
        }

        /// <summary>
        /// No longer affects the key. The key's hash input is a canonical, length-prefixed encoding of the key values
        /// (bam.data.repositories#22), so no delimiter is needed and none can be chosen badly.
        /// </summary>
        protected string PropertyDelimiter { get; set; }

        public override int GetHashCode()
        {
            return GetIntKeyHash();
        }

        public override bool Equals(object? obj)
        {
            if (obj is CompositeKeyAuditRepoData o)
            {
                return o.GetHashCode().Equals(GetHashCode());
            }
            return false;
        }
    }
}
