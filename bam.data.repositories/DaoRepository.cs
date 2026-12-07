/*
	Copyright © Bryan Apellanes 2015  
*/

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Bam.Data.Schema;
using Bam.Logging;

namespace Bam.Data.Repositories
{
    /// <summary>
    /// A repository that generates an underlying Dao
    /// for the types added.  Any values returned by a 
    /// call to Query are not fully hydrated (child lists
    /// won't be populated) as well as any child lists of child 
    /// list elements.  To ensure full hydration of
    /// the values call Retrieve(id) or Retrieve(uuid).    
    /// </summary>
    [Serializable] // for memory size calculation
    public class DaoRepository : Repository, IDaoRepository, ISchemaRepository, IGeneratesDaoAssembly, IHasTypeSchemaTempPathProvider, IQueryFilterable
    {
	    protected DaoRepository()
	    {
		    // A generated schema repository (this constructor) has always defaulted to a file named for its type alone,
		    // and deployed hosts keep data there (bam.protocol's session and profile stores), so that name is kept.
		    _typeNamedDefaultDatabase = GetType().FullName;
		    SchemaProvider = new SchemaProvider();
		    TypeToDaoGenerator = null!;
	    }

	    public DaoRepository(ISchemaProvider schemaProvider, IDaoGenerator daoGenerator, IWrapperGenerator wrapperGenerator)
        {
            this.SchemaProvider = schemaProvider;
            this.TypeToDaoGenerator = new TypeToDaoGenerator(SchemaProvider, daoGenerator, wrapperGenerator);

            this.TypeToDaoGenerator.SchemaWarning += (o, a) => FireEvent(SchemaWarning, a);

            this.TypeToDaoGenerator.GenerateDaoAssemblySucceeded += (o, a) =>
            {
                GenerateDaoAssemblyEventArgs args = (GenerateDaoAssemblyEventArgs)a;
                FireEvent(GenerateDaoAssemblySucceeded, args);
            };

            this.NullifyDaoAssemblyOnAddType = true;
            this.WrapByDefault = true;
            this.WarningsAsErrors = true;

            // No default database is made here: Database picks one on first read, so a caller that sets its own never
            // touches BAM_HOME (bam.data.repositories#33), and the default follows the final schema name (#28).
            this.Logger = Log.Default!;
        }

        public DaoRepository(ISchemaProvider schemaProvider, IDaoGenerator daoGenerator, IWrapperGenerator wrapperGenerator, IDatabase? database, ILogger? logger)
            : this(schemaProvider, daoGenerator, wrapperGenerator)
        {
            if (database is not null)
            {
                this.Database = database;
            }

            this.Logger = logger ?? Log.Default;
            this.Subscribe(Logger!);
        }

        protected TypeToDaoGenerator TypeToDaoGenerator
        {
            get; set;
        }

        protected ISchemaProvider SchemaProvider
        {
            get; set;
        }

        private string _daoNamespace = null!;
        /// <summary>
        /// The namespace to place generated classes into
        /// </summary>
        public string DaoNamespace
        {
            get
            {
	            if (TypeToDaoGenerator == null)
	            {
		            if (string.IsNullOrEmpty(_daoNamespace))
		            {
			            _daoNamespace = $"{_baseNamespace}.Dao";
		            }
		            return _daoNamespace;
	            }
                return TypeToDaoGenerator.DaoNamespace;
            }
            set
            {
	            _daoNamespace = value;
	            if (TypeToDaoGenerator != null)
	            {
		            TypeToDaoGenerator.DaoNamespace = value;
	            }
            }
        }

        string _baseNamespace = null!;

        /// <summary>
        /// The namespace containing POCO types to generate dao types for.  Setting
        /// the BaseNamespace also sets the DaoNamespace
        /// and WrapperNamespace.
        /// </summary>
        public string BaseNamespace
        {
            get => _baseNamespace;
            set
            {
                _baseNamespace = value;
                if (TypeToDaoGenerator != null)
                {
	                TypeToDaoGenerator.BaseNamespace = _baseNamespace;
                }
            }
        }

        private string _wrapperNamespace = null!;
        public string WrapperNamespace
        {
	        get
	        {
		        if (TypeToDaoGenerator == null)
		        {
			        if (string.IsNullOrEmpty(_wrapperNamespace))
			        {
				        _wrapperNamespace = $"{_baseNamespace}.Wrappers";
			        }
			        return _wrapperNamespace;
		        }

		        return TypeToDaoGenerator.WrapperNamespace;
	        }
	        set
	        {
		        _wrapperNamespace = value;
		        if (TypeToDaoGenerator != null)
		        {
			        TypeToDaoGenerator.WrapperNamespace = value;
		        }
	        }
        }
        
        /// <summary>
        /// Gets or sets a value indicating whether to
        /// keep the source generated by the TypeDaoGenerator
        /// </summary>
        public bool KeepSource
        {
            get => TypeToDaoGenerator.KeepSource;
            set => TypeToDaoGenerator.KeepSource = value;
        }

        public Func<IDaoSchemaDefinition, ITypeSchema, string> TypeSchemaTempPathProvider
        {
            get => TypeToDaoGenerator.TypeSchemaTempPathProvider;
            set => TypeToDaoGenerator.TypeSchemaTempPathProvider = value;
        }

        private string _schemaName = null!;
        public string SchemaName
        {
	        get
	        {
		        if (TypeToDaoGenerator == null)
		        {
			        return _schemaName;
		        }
		        return TypeToDaoGenerator.SchemaName;
	        }
	        set
	        {
		        _schemaName = value;
		        if (TypeToDaoGenerator != null)
		        {
			        TypeToDaoGenerator.SchemaName = value;
		        }
	        }
        }

        /// <summary>
        /// If true query results are wrapped
        /// to enable lazy loading of child collections;
        /// the default is true.  Can cause a performance
        /// hit for large result sets.
        /// </summary>
        public bool WrapByDefault
        {
            get;
            set;
        }

		private bool _warningsAsErrors;
		public virtual bool WarningsAsErrors
        {
            get => TypeToDaoGenerator != null ? TypeToDaoGenerator.WarningsAsErrors : _warningsAsErrors;
            set
            {
	            _warningsAsErrors = value;
	            if (TypeToDaoGenerator != null)
	            {
		            TypeToDaoGenerator.WarningsAsErrors = value;
	            }
            }
        }

		private IDatabase? _database;
		private readonly string? _typeNamedDefaultDatabase;

		/// <summary>
		/// The database this repository reads and writes. When none has been set, the first read picks the default sys
		/// database. Nothing is created under <c>BAM_HOME</c> until then, so a database set right after construction is
		/// the only one ever made (bam.data.repositories#33). An explicitly set database is never replaced; setting null
		/// goes back to the default, picked again on the next read.
		/// <para>
		/// For a repository built with a generator, the default is named for this repository's type and the schema name of
		/// its registered types (<see cref="DataSourceProvider.GetSysDatabaseFor(object)"/>). The first read registers the
		/// types added so far, as <see cref="Initialize"/> does, so the name doesn't depend on which method runs first, and
		/// repositories with different type sets get different files (bam.data.repositories#28). Only a read before any
		/// type is added falls back to the empty type set's name. A generated schema repository (the parameterless
		/// constructor) keeps the file named for its type alone, as before.
		/// </para>
		/// <para>
		/// Because that first read registers the types, it closes the type set just as the first operation does: add every
		/// type before reading <see cref="Database"/>. A type added afterwards is not generated, and <see cref="AddType(Type)"/>
		/// logs a warning (bam.data.repositories#36).
		/// </para>
		/// </summary>
		/// <remarks>
		/// Before bam.data.repositories#28 a repository built with a generator defaulted to the empty type set's file, one
		/// file shared by every such repository in the process. Data stored there is not moved; set <see cref="Database"/>
		/// to that file to keep using it.
		/// </remarks>
		[AllowNull]
		public IDatabase Database
		{
			get
			{
				IDatabase? database = _database;
				if (database is not null)
				{
					return database;
				}

				// Two first reads at once may each build the default; only one is kept, and both name the same file.
				Interlocked.CompareExchange(ref _database, CreateDefaultDatabase(), null);
				return _database!;
			}
			set => _database = value;
		}

		private IDatabase CreateDefaultDatabase()
		{
			if (_typeNamedDefaultDatabase is not null)
			{
				return DataSourceProvider.Current.GetSysDatabase(_typeNamedDefaultDatabase);
			}

			if (TypeToDaoGenerator is not null && StorableTypes.Any())
			{
				// Not the virtual Initialize: an override may read Database (DaoInheritanceRepository does).
				RegisterStorableTypes();
			}

			return DataSourceProvider.Current.GetSysDatabaseFor(this);
		}

		[Verbosity(VerbosityLevel.Information)]
		public event EventHandler GenerateDaoAssemblySucceeded = null!;

		public IDaoSchemaDefinition SchemaDefinition => TypeToDaoGenerator.DaoSchemaDefinitionCreateResult.DaoSchemaDefinition;

		TypeSchema _typeSchema = null!;
		public ITypeSchema TypeSchema
		{
			get
			{
                if(_typeSchema == null)
                {
                    Initialize();
                    _typeSchema = SchemaProvider?.CreateTypeSchema(StorableTypes, SchemaName)!;
                }
                return _typeSchema!;
			}
		}

        [Verbosity(VerbosityLevel.Warning, SenderMessageFormat = "Missing {PropertyType} property: {ClassName}.{PropertyName}")]
        public event EventHandler SchemaWarning = null!;

        Assembly? _daoAssembly = null;
        /// <summary>
        /// The assembly to look for Dao definitions in.
        /// This may or may not be generated and can be
        /// user/developer specified.
        /// </summary>
        public Assembly DaoAssembly
        {
            get => _daoAssembly;
            set
            {
                _daoAssembly = value;
                NullifyDaoAssemblyOnAddType = false;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether adding a type sets the 
        /// DaoAssembly to null, effectively requiring that it be regenerated.  
        /// Directly setting the DaoAssembly sets this to false.  If the 
        /// DaoAssembly has already been set, and you wish for it not to be reset, 
        /// set this to false.  The default value is true.
        /// </summary>
        protected bool NullifyDaoAssemblyOnAddType { get; set; }

        protected EnsureSchemaStatus SchemaStatus { get; set; }
        /// <summary>
        /// Generates a Dao Assembly for the underlying 
        /// storable types if it has not yet been generated.
        /// </summary>
        /// <returns></returns>
		public Assembly EnsureDaoAssemblyAndSchema(bool useExisting = true)
        {            
            if (_daoAssembly == null)
            {
                _daoAssembly = GenerateDaoAssembly(useExisting);
            }

            Args.ThrowIfNull(Database, "Database");
            if (SchemaStatus == EnsureSchemaStatus.Invalid) 
            {
                MultiTargetLogger logger = new MultiTargetLogger();
                Subscribers.Each(l => logger.AddLogger(l));
                SchemaStatus = Database.TryEnsureSchema(_daoAssembly.GetTypes().First(type => type.HasCustomAttributeOfType(out TableAttribute attr) && attr.ConnectionName.Equals(SchemaName)), logger);
            }

            return _daoAssembly;
        }

        public sealed override void Subscribe(ILogger? logger)
        {
            TypeToDaoGenerator.Subscribe(logger);
            SchemaProvider.Subscribe(logger);
            base.Subscribe(logger);
        }

        /// <summary>
        /// Sets the DaoNamespace to equal the namespace
        /// of the specified type with the suffix `.Dao`.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public string SetDaoNamespace<T>()
        {
            return SetDaoNamespace(typeof(T));
        }

        /// <summary>
        /// Sets the DaoNamespace to equal the namespace of the specified
        /// type with the suffix `.Dao`.
        /// </summary>
        /// <param name="type"></param>
        /// <returns></returns>
        public string SetDaoNamespace(Type type)
        {
            DaoNamespace = $"{type.Namespace}.Dao";
            return DaoNamespace;
        }

        public Assembly? GenerateDaoAssembly(bool useExisting = true)
        {
            Initialize();
            _daoAssembly = TypeToDaoGenerator.GetDaoAssembly(useExisting);
            Log.WarnIf(_daoAssembly == null, "Unable to generate dao assembly");
            return _daoAssembly;
        }

        bool _isInitialized;
		readonly object _initLock = new object();
		public virtual void Initialize()
		{
            if (!_isInitialized)
            {
                lock (_initLock)
                {
                    if (!_isInitialized)
                    {
                        if (!StorableTypes.Any())
                        {
                            throw new InvalidOperationException("No types were specified.  Call AddType for each type to store.");
                        }
                        RegisterStorableTypes();
                    }
                }
            }
		}

		/// <summary>
		/// Hands the types added so far to the DAO generator, once. The part of <see cref="Initialize"/> that fixes the
		/// schema name; callers have checked that there is at least one type.
		/// </summary>
		private void RegisterStorableTypes()
		{
			lock (_initLock)
			{
				if (_isInitialized)
				{
					return;
				}

				_isInitialized = true;
				if (TypeToDaoGenerator != null)
				{
					TypeToDaoGenerator.AddTypes(StorableTypes);
				}
			}
		}

        public void AddReferenceAssemblies(params Assembly[] assemblies)
        {
            foreach(Assembly assembly in assemblies)
            {
                TypeToDaoGenerator.AddReferenceAssembly(assembly);
            }
        }

        /// <summary>
        /// Convert the specified instance to its dynamic
        /// json safe representation.
        /// </summary>
        /// <param name="instance"></param>
        /// <returns></returns>
        public object ToDto(object instance)
        {
            Type daoType = GetDaoType(instance.GetType());
            Dao o = (Dao)daoType.Construct();
            o.CopyProperties(instance);
            return o.ColumnsToJsonSafe();
        }

        /// <summary>
        /// Add the specified type as a storable type.
        /// When the underlying schema is generated for the 
        /// specified type, it is analyzed for its 
        /// relationships to other types and those types are
        /// included in the resulting schema.
        /// </summary>
        /// <param name="type"></param>
		public override void AddType(Type type)
		{
			if (type.GetProperty("Id") == null &&
				type.GetFirstProperyWithAttributeOfType<KeyAttribute>() == null)
			{
				throw new NoIdPropertyException(type);
			}
            if(!StorableTypes.Any())
            {
                SetDaoNamespace(type);
            }
			base.AddType(type);
            if (_isInitialized && TypeToDaoGenerator != null && !TypeToDaoGenerator.Types.Contains(type))
            {
                // The generator took its types when they were registered (Initialize, or the first read of a default
                // Database); a later type never reaches it (bam.data.repositories#36).
                Logger?.Warning("{0} was added after this repository's types were registered, so no DAO will be generated for it. Add every type before the first operation or the first read of Database.", type.FullName!);
            }

            if (NullifyDaoAssemblyOnAddType)
            {
                _daoAssembly = null;
            }
		}

		/// <summary>
		/// Creates (Saves) the specified instance of T.  While
		/// the parameter value specified will be updated with 
		/// the newly assigned Id, one should favor using the
		/// return value instead as it will be an augmented extension
		/// of T.
		/// </summary>
		/// <typeparam name="T"></typeparam>
		/// <param name="toCreate"></param>
		/// <returns></returns>
		public override T Create<T>(T toCreate)
		{
			return (T)Create((object)toCreate);
		}
        public override object Create(object toCreate)
        {
            return Create(toCreate.GetType(), toCreate);
        }

        /// <summary>
        /// Create the specified object instance as the specified type.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="toCreate">The object instance to create.</param>
        /// <returns>A wrapped copy of the stored instance, or null when the write fails or the database refuses it; see
        /// <c>LastException</c> for the database's error. A two-pass save (a POCO with child or xref collections) commits the row before saving the collections, so a null
        /// result can follow a partial write when the second pass is refused (bam.data.repositories#32).</returns>
        public override object Create(Type type, object toCreate)
		{
			try
			{
				Initialize();
				Type daoType = GetDaoType(GetBaseType(type));
				Dao daoInstance = daoType.Construct<Dao>();
				daoInstance.ForceInsert = true;
				object poco = SaveDaoInstanceProperties(toCreate, daoInstance);
				return poco;
			}
			catch (Exception ex)
			{
				LastException = Unwrap(ex);
				OnCreateFailed(new RepositoryEventArgs(LastException));
				return null!;
			}
		}

		public override T Retrieve<T>(int id)
		{
			return Retrieve<T>((ulong)id);
		}

		public override T Retrieve<T>(long id)
		{
			return (T)Retrieve(typeof(T), id)!;
		}

        public override T Retrieve<T>(ulong id)
        {
            return (T)Retrieve(typeof(T), id)!;
        }

        public override object Retrieve(Type objectType, long id)
        {
            try
            {
                Initialize();
                Dao daoInstance = GetDaoInstanceById(objectType, id);
                if (daoInstance != null)
                {
                    return CreateWrapperCopy(objectType, daoInstance);
                }
                return null!;
            }
            catch (Exception ex)
            {
                LastException = ex;
                OnRetrieveFailed(new RepositoryEventArgs(ex));
                return null!;
            }
        }

        public override object Retrieve(Type objectType, ulong id)
		{
			try
			{
				Initialize();
				Dao daoInstance = GetDaoInstanceById(objectType, id);
				if (daoInstance != null)
				{
					return CreateWrapperCopy(objectType, daoInstance);
				}
				return null!;
			}
			catch (Exception ex)
			{
				LastException = ex;
				OnRetrieveFailed(new RepositoryEventArgs(ex));
				return null!;
			}
		}

        /// <summary>
        /// Retrieve the object with the specified uuid.
        /// </summary>
        /// <typeparam name="T">The type.</typeparam>
        /// <param name="uuid"></param>
        /// <returns></returns>
        public override T Retrieve<T>(string uuid)
        {
            return (T)Retrieve(typeof(T), uuid)!;
        }

        /// <summary>
        /// Retrieve the object with the specified uuid.
        /// </summary>
        /// <param name="objectType">The type.</param>
        /// <param name="uuid">The universally unique identifier.</param>
        /// <returns>The result.</returns>
		public override object Retrieve(Type objectType, string uuid)
		{
			try
			{
				Initialize();
				Dao daoInstance = GetDaoInstanceByUniversalIdentifier(objectType, uuid);
				if (daoInstance != null)
				{
					return CreateWrapperCopy(objectType, daoInstance);
				}
				return null!;
			}
			catch (Exception ex)
			{
				LastException = ex;
				OnRetrieveFailed(new RepositoryEventArgs(ex));
				return null!;
			}
		}

        /// <summary>
        /// Retrieve all entries for the specified generic type.
        /// </summary>
        /// <typeparam name="T">The type.</typeparam>
        /// <returns>A collection of results.</returns>
		public override IEnumerable<T> RetrieveAll<T>()
		{
            WarnRetrieveAll(typeof(T));
			return RetrieveAll(typeof(T)).CopyAs<T>();
		}

        /// <summary>
        /// Retrieve all entries for the specified type.
        /// </summary>
        /// <param name="dtoOrPocoType">The type.</param>
        /// <returns>A collection of results.</returns>
		public override IEnumerable<object> RetrieveAll(Type dtoOrPocoType)
		{
            Args.ThrowIfNull(Database, "Database");

            Type pocoType = GetBaseType(dtoOrPocoType);
            Type daoType = GetDaoType(pocoType);
            MethodInfo getterMethod = daoType.GetMethod("LoadAll", new Type[] { typeof(Database) })!;
            return new List<object>((IEnumerable<object>)getterMethod!.Invoke(null, new object[] { Database })!);
        }

        /// <summary>
        /// Retrieve all entries of the specified type in the specified batch size.
        /// </summary>
        /// <param name="dtoOrPocoType">The type.</param>
        /// <param name="batchSize">The batch size.</param>
        /// <param name="processor">The action to perform on each batch.</param>
        public override void BatchRetrieveAll(Type dtoOrPocoType, int batchSize, Action<IEnumerable<object>> processor)
        {
            Args.ThrowIfNull(Database, "Database");

            Type pocoType = GetBaseType(dtoOrPocoType);
            Type daoType = GetDaoType(pocoType);
            MethodInfo getterMethod = daoType.GetMethod("BatchAll", new Type[] { typeof(Database) })!;
            getterMethod!.Invoke(null, new object[] { batchSize, processor, Database });
        }

        /// <summary>
        /// Execute a non typed query.
        /// </summary>
        /// <param name="propertyName">The property.</param>
        /// <param name="value">The value.</param>
        /// <returns>A collection of results.</returns>
		public override IEnumerable<object> Query(string propertyName, object value)
		{
			return Query(DefaultType, Bam.Data.Query.Where(propertyName) == value).CopyAs(DefaultType);
		}

        /// <summary>
        /// Execute a query.
        /// </summary>
        /// <remarks>
        /// Note: hat this method retrieves all the instances of the specified type and then filters them using the specified filterPredicate function.  This will have a detrimental affect on performance if many entries exist for the specified type.
        /// </remarks>
        /// <typeparam name="T">The type.</typeparam>
        /// <param name="filterPredicate">The filter predicate.</param>
        /// <returns>A collection of results.</returns>
        public override IEnumerable<T> Query<T>(Func<T, bool> filterPredicate)
		{
            WarnRetrieveAll<T>();
            return RetrieveAll(typeof(T)).CopyAs<T>().Where(filterPredicate);
		}

        /// <summary>
        /// Execute a query.
        /// </summary>
        /// <remarks>
        /// Note: hat this method retrieves all the instances of the specified type and then filters them using the specified filterPredicate function.  This will have a detrimental affect on performance if many entries exist for the specified type.
        /// </remarks>
        /// <param name="type">The type.</param>
        /// <param name="filterPredicate">The filter predicate.</param>
        /// <returns>A collection of results.</returns>
		public override IEnumerable<object> Query(Type type, Func<object, bool> filterPredicate)
		{
            WarnRetrieveAll(type);
            return RetrieveAll(type).CopyAs(type).Where(filterPredicate);
		}

        /// <summary>
        /// Execute a query using the specified dynamic object as equality filters.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="queryArguments"></param>
        /// <returns>A collection of results.</returns>
		public override IEnumerable<T> Query<T>(dynamic queryArguments) 
		{
            if(queryArguments is QueryFilter casted)
            {
                return Query<T>(casted);
            }
            return Query<T>((QueryFilter)QueryFilter.FromDynamic(queryArguments));
		}

        /// <summary>
        /// Execute a query using the specified arguments as equality filters.
        /// </summary>
        /// <typeparam name="T">The type.</typeparam>
        /// <param name="queryArguments">The query arguments.</param>
        /// <returns>A collection of results.</returns>
        public override IEnumerable<T> Query<T>(Dictionary<string, object> queryArguments)
        {
            QueryFilter filter = CreateQueryFilter(queryArguments);
            return Query<T>(filter);
        }

        /// <summary>
        /// Execute a query using the specified arguments as equality filters.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="queryArguments">The query arguments.</param>
        /// <returns>A collection of results.</returns>
        public override IEnumerable<object> Query(Type type, Dictionary<string, object> queryArguments)
        {
            QueryFilter filter = CreateQueryFilter(queryArguments);
            return Query(type, filter);
        }

        /// <summary>
        /// Update the specified object instance.
        /// </summary>
        /// <typeparam name="T">The type.</typeparam>
        /// <param name="toUpdate">The object instance to update.</param>
        /// <returns>The updated object instance.</returns>
        public override T Update<T>(T toUpdate)
		{
			return (T)Update((object)toUpdate!)!;
		}

        /// <summary>
        /// Update the specified object instance.
        /// </summary>
        /// <param name="toUpdate">The object instance to update.</param>
        /// <returns>A wrapped copy of the specified objec instance, or null in the case of an exception.  See `LastException` to determine what exception occurred.</returns>
        public override object Update(object toUpdate)
        {
            return Update(toUpdate.GetType(), toUpdate);
        }

        /// <summary>
        /// Update the specified object instance.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="toUpdate">The object instance to update.</param>
        /// <returns>A wrapped copy of the specified object instance, or null when the write fails or the database refuses it; see
        /// <c>LastException</c> for the database's error. A two-pass save (a POCO with child or xref collections) commits the row before saving the collections, so a null
        /// result can follow a partial write when the second pass is refused (bam.data.repositories#32).</returns>
        public override object Update(Type type, object toUpdate)
		{
			try
			{
				Initialize();
				Dao daoInstance = GetDaoInstanceById(type, GetIdValue(toUpdate)!.Value);
				return SaveDaoInstanceProperties(toUpdate, daoInstance);
			}
			catch (Exception ex)
			{
				LastException = Unwrap(ex);
				OnUpdateFailed(new RepositoryEventArgs(LastException));
				return null!;
			}
		}

        /// <summary>
        /// Delete the specified object instance.
        /// </summary>
        /// <typeparam name="T">The type.</typeparam>
        /// <param name="toDelete">The object instance to delete.</param>
        /// <returns>A value that indicates whether the operation succeeded.</returns>
		public override bool Delete<T>(T toDelete)
		{
			return Delete((object)toDelete!);
		}

        /// <summary>
        /// Delete the specified object instance.
        /// </summary>
        /// <param name="toDelete">The object instance to delete.</param>
        /// <returns>A value that indicates whether the operation succeeded.</returns>
        public override bool Delete(object toDelete)
        {
            return Delete(toDelete.GetType(), toDelete);
        }

        /// <summary>
        /// Delete the specified instance.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="toDelete">The object instance to delete.</param>
        /// <returns>A value that indicates whether the operation succeeded.</returns>
        public override bool Delete(Type type, object toDelete)
		{
			try
			{
				Initialize();
                ulong id = GetIdValue(toDelete)!.Value;
                object daoInstance = GetDaoInstanceById(type, id);
				if (daoInstance != null)
				{
					MethodInfo deleteMethod = daoInstance.GetType().GetMethod("Delete", new Type[] { typeof(Database) })!;
					deleteMethod!.Invoke(daoInstance, new object[] { Database });
					return true;
				}
                throw new InstanceNotFoundException(type, id);
			}
			catch (Exception ex)
			{
				LastException = ex;
				OnDeleteFailed(EventArgs.Empty);
				return false;
			}
		}

        /// <summary>
        /// Execute the specified expression as a query.
        /// </summary>
        /// <typeparam name="T">The type to query.</typeparam>
        /// <param name="expression">The expression.</param>
        /// <returns></returns>
        public IEnumerable<T> Query<T>(Expression<Func<T, bool>> expression) where T : class, new()
        {
            DaoExpressionFilter expressionFilter = new DaoExpressionFilter(Logger);
            return Query<T>(expressionFilter.Where<T>(expression));
        }

		#region IDaoRepository Members
        
        /// <summary>
        /// Execute the specified query.
        /// </summary>
        /// <typeparam name="T">The type to query.</typeparam>
        /// <param name="query">The query.</param>
        /// <returns></returns>
		public override IEnumerable<T> Query<T>(IQueryFilter query)
		{
			Type pocoType = typeof(T);
            IEnumerable daoResults = Query(pocoType, query);
            return daoResults.CopyAs<T>();
        }

        /// <summary>
        /// Execute the specified query.
        /// </summary>
        /// <param name="pocoType">The type to query.</param>
        /// <param name="query">The query.</param>
        /// <returns></returns>
        public override IEnumerable<object> Query(Type pocoType, IQueryFilter query)
        {
            return Query(pocoType, query, WrapByDefault);
        }

        /// <summary>
        /// Execute the specified query.
        /// </summary>
        /// <param name="pocoType">The type to query.</param>
        /// <param name="query">The query.</param>
        /// <param name="wrap">A value that indicates whether to wrap the results.</param>
        /// <returns></returns>
        public IEnumerable<object> Query(Type pocoType, IQueryFilter query, bool wrap)
        {
            Type daoType = GetDaoType(pocoType);
            if(daoType == null)
            {
                return new List<object>();
            }
            MethodInfo? whereMethod = daoType.GetMethod("Where", new Type[] { typeof(QueryFilter), typeof(Database) });
            IEnumerable daoResults = (IEnumerable)whereMethod!.Invoke(null, new object[] { query, Database })!;
            if (wrap)
            {
                object[] results = Wrap(pocoType, daoResults!).ToArray();
                return results;
            }
            else
            {
                object[] results = daoResults!.CopyAs(pocoType).ToArray();
                return results;
            }
        }
        #endregion

        /// <summary>
        /// Get the first result for the specified query.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="query"></param>
        /// <returns></returns>
        public T First<T>(IQueryFilter query) where T: new()
        {
            return Top<T>(1, query).FirstOrDefault()!;
        }

        /// <summary>
        /// Retrieve the top results for the specified query.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="count"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public IEnumerable<T> Top<T>(int count, IQueryFilter query) where T : new()
        {
            return Top(count, typeof(T), query).CopyAs<T>();
        }

        /// <summary>
        /// Retrieve the top results for the specified query.
        /// </summary>
        /// <param name="count">The number of results to return.</param>
        /// <param name="query">The query.</param>
        /// <param name="sortByColumn">The column to sort by.</param>
        /// <param name="sortOrder">The order to sort by.</param>
        /// <returns>IEnumerable</returns>
        public IEnumerable<T> Top<T>(int count, IQueryFilter query, string sortByColumn, SortOrder sortOrder) where T : new()
        {
            return Top(count, typeof(T), query, sortByColumn, sortOrder).CopyAs<T>();
        }

        /// <summary>
        /// Retrieve the top results for the specified query.
        /// </summary>
        /// <param name="count">The number of results to return.</param>
        /// <param name="pocoType">The type of the poco.</param>
        /// <param name="query">The query.</param>
        /// <returns>IEnumerable</returns>
        public IEnumerable Top(int count, Type pocoType, IQueryFilter query)
        {
            return Top(count, pocoType, query, null!, SortOrder.Ascending, WrapByDefault);
        }

        /// <summary>
        /// Retrieve the top results for the specified query.
        /// </summary>
        /// <param name="count">The number of results to return.</param>
        /// <param name="pocoType">The type of the poco.</param>
        /// <param name="query">The query.</param>
        /// <param name="sortByColumn">The column to sort by.</param>
        /// <returns>IEnumerable</returns>
        public IEnumerable Top(int count, Type pocoType, IQueryFilter query, string sortByColumn)
        {
            return Top(count, pocoType, query, sortByColumn, SortOrder.Ascending, WrapByDefault);
        }

        /// <summary>
        /// Retrieve the top results for the specified query.
        /// </summary>
        /// <param name="count">The number of results to return.</param>
        /// <param name="pocoType">The type of the poco.</param>
        /// <param name="query">The query.</param>
        /// <param name="sortByColumn">The column to sort by.</param>
        /// <param name="sortOrder">The order to sort by.</param>
        /// <returns>IEnumerable</returns>
        public IEnumerable Top(int count, Type pocoType, IQueryFilter query, string sortByColumn, SortOrder sortOrder)
        {
            return Top(count, pocoType, query, sortByColumn, sortOrder, WrapByDefault);
        }

        /// <summary>
        /// Retrieve the top results for the specified query.
        /// </summary>
        /// <param name="count">The number of results to return.</param>
        /// <param name="pocoType">The type of the poco.</param>
        /// <param name="query">The query.</param>
        /// <param name="sortByColumn">The column to sort by.</param>
        /// <param name="sortOrder">The order to sort by.</param>
        /// <param name="wrap">A value that indicates whether to wrap the return values.</param>
        /// <returns>IEnumerable</returns>
        public IEnumerable Top(int count, Type pocoType, IQueryFilter query, string sortByColumn, SortOrder sortOrder, bool wrap)
        {
            Type daoType = GetDaoType(pocoType);
            MethodInfo topMethod = daoType.GetMethod("Top", new Type[] { typeof(int), typeof(QueryFilter), typeof(string), typeof(SortOrder), typeof(Database) })!;
            IEnumerable daoResults = (IEnumerable)topMethod!.Invoke(null, new object[] { count, query, sortByColumn, sortOrder, Database })!;
            if (wrap)
            {
                object[] results = Wrap(pocoType, daoResults!).ToArray();
                return results;
            }
            else
            {
                object[] results = daoResults!.CopyAs(pocoType).ToArray();
                return results;
            }
        }

        #region ISchemaRepository Members

        /// <summary>
        /// Set one entry matching the specified filter. If none exists, one is created.
        /// </summary>
        public void SetOneWhere<T>(IQueryFilter where) where T : new()
        {
            Type daoType = GetDaoType(typeof(T));
            MethodInfo method = daoType.GetMethod("GetOneWhere", new Type[] { typeof(QueryFilter), typeof(IDatabase) })!;
            method.Invoke(null, new object[] { where, Database });
        }

        /// <summary>
        /// Get one entry matching the specified filter. If none exists, one is created.
        /// </summary>
        public T? GetOneWhere<T>(IQueryFilter where) where T : new()
        {
            Type daoType = GetDaoType(typeof(T));
            MethodInfo method = daoType.GetMethod("GetOneWhere", new Type[] { typeof(QueryFilter), typeof(IDatabase) })!;
            object? daoResult = method.Invoke(null, new object[] { where, Database });
            if (daoResult == null) return default;
            Type wrapperType = GetWrapperType<T>();
            T data = ((Dao)daoResult).CopyAs<T>();
            return new DaoRepoData<T>(data, this);
        }

        /// <summary>
        /// Execute a query that should return only one result.
        /// </summary>
        public T? OneWhere<T>(IQueryFilter where) where T : new()
        {
            Type daoType = GetDaoType(typeof(T));
            MethodInfo method = daoType.GetMethod("OneWhere", new Type[] { typeof(QueryFilter), typeof(IDatabase) })!;
            object? daoResult = method.Invoke(null, new object[] { where, Database });
            if (daoResult == null) return default;
            Type wrapperType = GetWrapperType<T>();
            T data = (T)((Dao)daoResult).CopyAs(wrapperType, this)!;
            return new DaoRepoData<T>(data, this);
        }

        /// <summary>
        /// Execute a query and return the results.
        /// </summary>
        public IEnumerable<T> Where<T>(IQueryFilter where) where T : new()
        {
            Type daoType = GetDaoType(typeof(T));
            MethodInfo method = daoType.GetMethod("Where", new Type[] { typeof(QueryFilter), typeof(IDatabase) })!;
            IEnumerable daoResults = (IEnumerable)method.Invoke(null, new object[] { where, Database })!;
            return Wrap<T>(daoResults);
        }

        /// <summary>
        /// Execute a query and return the specified number of results.
        /// </summary>
        public IEnumerable<T> TopWhere<T>(int count, IQueryFilter where) where T : new()
        {
            return Top<T>(count, where);
        }

        /// <summary>
        /// Return the count of entries for the specified type.
        /// </summary>
        public long Count<T>() where T : new()
        {
            Type daoType = GetDaoType(typeof(T));
            MethodInfo method = daoType.GetMethod("Count", new Type[] { typeof(IDatabase) })!;
            return (long)method.Invoke(null, new object[] { Database })!;
        }

        /// <summary>
        /// Execute a query and return the number of results.
        /// </summary>
        public long CountWhere<T>(IQueryFilter where) where T : new()
        {
            Type daoType = GetDaoType(typeof(T));
            Type columnsType = GetColumnsType(daoType);
            Type whereDelegateType = typeof(WhereDelegate<>).MakeGenericType(columnsType);
            MethodInfo method = daoType.GetMethod("Count", new Type[] { whereDelegateType, typeof(IDatabase) })!;
            object whereDelegate = CreateWhereDelegateForFilter(columnsType, where);
            return (long)method.Invoke(null, new object[] { whereDelegate, Database })!;
        }

        /// <summary>
        /// Process all entries in batches.
        /// </summary>
        public async Task BatchAll<T>(int batchSize, Action<IEnumerable<T>> processor) where T : new()
        {
            await Task.Run(() =>
            {
                long lastId = 0;
                while (true)
                {
                    QueryFilter filter = new QueryFilter("Id") > Filter.Value(lastId);
                    IEnumerable<T> batch = Top<T>(batchSize, filter, "Id", SortOrder.Ascending);
                    T[] items = batch.ToArray();
                    if (items.Length == 0) break;
                    processor(items);
                    if (items.Length < batchSize) break;
                    // Get the last Id from the batch for pagination
                    PropertyInfo? idProp = typeof(T).GetProperty("Id");
                    if (idProp != null)
                    {
                        object? idVal = idProp.GetValue(items[^1]);
                        if (idVal is long l) lastId = l;
                        else if (idVal is ulong ul) lastId = (long)ul;
                        else if (idVal is int i) lastId = i;
                        else break;
                    }
                    else break;
                }
            });
        }

        private Type GetColumnsType(Type daoType)
        {
            return daoType.Assembly.GetType($"{daoType.FullName}Columns")!;
        }

        /// <summary>
        /// Creates a WhereDelegate&lt;TColumns&gt; that returns the specified IQueryFilter,
        /// ignoring the columns parameter. This allows generic IQueryFilter-based methods
        /// to call DAO static methods that expect type-specific WhereDelegate&lt;TColumns&gt;.
        /// </summary>
        private object CreateWhereDelegateForFilter(Type columnsType, IQueryFilter filter)
        {
            Type whereDelegateType = typeof(WhereDelegate<>).MakeGenericType(columnsType);
            ParameterExpression param = Expression.Parameter(columnsType, "c");
            ConstantExpression filterConstant = Expression.Constant(filter, typeof(IQueryFilter));
            var lambda = Expression.Lambda(whereDelegateType, filterConstant, param);
            return lambda.Compile();
        }

        #endregion

        Dictionary<Type, Type> _daoTypeLookup = new Dictionary<Type, Type>();
        object _daoTypeResolverLock = new object();

        /// <summary>
        /// Gets the dao type for the specified poco type.
        /// </summary>
        /// <param name="pocoType"></param>
        /// <returns></returns>
		public Type GetDaoType(Type pocoType)
		{
            if (_daoTypeLookup.ContainsKey(pocoType))
            {
                return _daoTypeLookup[pocoType];
            }
            else
            {
                lock (_daoTypeResolverLock)
                {
                    Assembly daoAssembly = EnsureDaoAssemblyAndSchema();
                    Type baseType = GetBaseType(pocoType);
                    
                    Type daoType = daoAssembly.GetType("{0}.{1}".Format(DaoNamespace, baseType.Name))!;
                    if (daoType == null)
                    {
                        Type[] daoTypes = daoAssembly.GetTypes().Where(t => t.Name.Equals(baseType.Name) && t.IsSubclassOf(typeof(Dao))).ToArray();
                        Type first = daoTypes.FirstOrDefault()!;
                        if(daoTypes.Length > 1)
                        {
                            Logger.Warning("Multiple dao types found for poco type ({0}), using ({1}): {3}", pocoType.FullName!, first!.FullName!, string.Join(",", daoTypes.Select(t => t.FullName).ToArray()));
                        }
                        daoType = first!;
                    }

                    if (daoType == null)
                    {
                        Logger.Warning("{0}", DescribeMissingDaoType(pocoType, daoAssembly, baseType, DaoNamespace));
                    }
                    else
                    {
                        _daoTypeLookup.Set(pocoType, daoType);
                    }

                    return daoType!;
                }
            }
		}

        /// <summary>
        /// The warning text for a poco type whose dao type isn't in the dao assembly. The dao assembly is usually
        /// generated and loaded from bytes, so it is named by its path when it has one and by its full name otherwise.
        /// </summary>
        public static string DescribeMissingDaoType(Type pocoType, Assembly daoAssembly, Type baseType, string daoNamespace)
        {
            return $"Unable to get dao type for pocoType ({pocoType.FullName}): \r\n\tDao Assembly={daoAssembly.GetFilePathOrName()}, \r\n\tBase Type={baseType.Name}, \r\n\tDaoNamespace={daoNamespace}";
        }

        /// <summary>
        /// Get the wrapper type for the specified developer defined
        /// dto of type T
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
		public Type GetWrapperType<T>() where T : new()
		{
			return GetWrapperType(typeof(T));
		}

		/// <summary>
		/// Get the wrapper type for the specified poco type.
		/// Will not return null unless the specified pocoType
		/// is null.
		/// </summary>
		/// <param name="baseOrWrapperType"></param>
		/// <returns></returns>
		public Type GetWrapperType(Type baseOrWrapperType)
		{
			if (baseOrWrapperType == null || baseOrWrapperType.Name.EndsWith("Wrapper"))
			{
				return baseOrWrapperType!;
			}

			Type daoType = GetDaoType(baseOrWrapperType);
			Type dto = daoType.Assembly.GetType("{0}.{1}Wrapper".Format(WrapperNamespace, baseOrWrapperType.Name))!;
			Type result = dto ?? baseOrWrapperType;
			return result;
		}

        /// <summary>
        /// Gets the base poco type by analyzing the naming convention
        /// of the specified wrapperType.
        /// </summary>
        /// <param name="wrapperType"></param>
        /// <returns></returns>
		public Type GetBaseType(Type wrapperType)
		{
			string baseTypeName = wrapperType.Name.EndsWith("Wrapper") ? wrapperType.Name.Truncate("Wrapper".Length) : wrapperType.Name;
			Type? baseType = TypeSchema?.Tables.FirstOrDefault(t => t.Name.Equals(baseTypeName));
			Type result = baseType ?? wrapperType;
			return result;
		}

        /// <summary>
        /// Create a wrapper copy of the specified dao collection.
        /// </summary>
        /// <param name="baseType"></param>
        /// <param name="daoCollection"></param>
        /// <returns></returns>
        public IEnumerable<object> Wrap(Type baseType, IEnumerable daoCollection)
        {
            foreach (object value in daoCollection)
            {
                yield return CreateWrapperCopy(baseType, (Dao)value);
            }
        }

        /// <summary>
        /// Create a wrapper copy of the specified dao collection.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="daoCollection"></param>
        /// <returns></returns>
        public IEnumerable<T> Wrap<T>(IEnumerable daoCollection) where T : new()
        {
            foreach (object value in daoCollection)
            {
                yield return new DaoRepoData<T>((T)CreateWrapperCopy(typeof(T), (Dao)value), this);
            }
        }

        /// <summary>
        /// Copy the specified base instance as a wrapper instance to enable lazy loading 
        /// of List and array properties.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="baseInstance"></param>
        /// <returns></returns>
        public T Wrap<T>(T baseInstance)
        {
            return (T)Wrap(typeof(T), baseInstance!);
        }

        /// <summary>
        /// Copy the specified base instance as a wrapper instance to enable lazy loading 
        /// of List and array properties.
        /// </summary>
        /// <param name="baseType"></param>
        /// <param name="instance"></param>
        /// <returns></returns>
        public object Wrap(Type baseType, object instance)
        {
            object result = ConstructWrapper(baseType);
            result.CopyProperties(instance);
            SetParentProperties(result);

            return result;
        }

        /// <summary>
        /// Create an instance of the wrapper type of the specified base type.
        /// </summary>
        /// <param name="baseType"></param>
        /// <returns></returns>
		public object ConstructWrapper(Type baseType)
		{
            Type wrapperType = GetWrapperType(baseType);
			ConstructorInfo ctor = wrapperType.GetConstructor(new Type[] { typeof(DaoRepository) })!;
            object result;
			if (ctor == null)
			{
				ctor = wrapperType.GetConstructor(Type.EmptyTypes)!;
				if (ctor == null)
				{
					Args.Throw<InvalidOperationException>(
						"The specified type {0} doesn't have a parameterless constructor and no constructor taking a single parameter of type {1}",
						baseType.FullName!, typeof(DaoRepository).FullName!);
				}

				result = ctor!.Invoke(new object[] { });
			}
			else
			{
				result = ctor.Invoke(new object[] { this });
			}

			return result;
		}

        /// <summary>
        /// Gets the dao equivalent of the specified poco.
        /// </summary>
        /// <param name="poco"></param>
        /// <returns></returns>
		public IDao GetDaoInstance(object poco) // required by generated code
		{
			ulong id = GetIdValue(poco)!.Value;
			Dao dao = GetDaoInstanceById(poco.GetType(), id);
			return dao;
		}

        /// <summary>
        /// Set the collection values on the specified dao by copying them from the appropriate property of the specified poco.
        /// </summary>
        /// <param name="poco"></param>
        /// <param name="daoInstance"></param>
        /// <returns></returns>
		public bool SetDaoCollectionValues(object poco, IDao daoInstance)
		{
			List<ITypeFk> fkDescriptors = TypeSchema.ForeignKeys.Where(tfk => tfk.PrimaryKeyType == GetBaseType(poco.GetType())).ToList();
			bool result = false;
			foreach (TypeFk fkDescriptor in fkDescriptors)
			{
				PropertyInfo childCollectionDaoProperty = GetChildCollectionDaoPropertyForTypeFk(fkDescriptor);
				IEnumerable values = (IEnumerable)fkDescriptor.CollectionProperty.GetValue(poco)! ?? new object[] { };
				IAddable daoCollection = (IAddable)childCollectionDaoProperty.GetValue(daoInstance)!;
				foreach (object o in values)
				{
                    // TODO: define IMetaProvider and inject; extract this code
					Meta.SetUuid(o);
                    Meta.SetCuid(o);
                    // **

                    // The parent is saved, so the child's foreign key is known now: set it before the copy, so a key
                    // computed from it (CompositeKey, CompositeKeyId) is stored with the real parent rather than 0
                    // (bam.data.repositories#47).
                    SetForeignKey(fkDescriptor, o, daoInstance);

					Dao dao = GetDaoType(GetBaseType(o.GetType())).Construct<Dao>();
					dao.CopyProperties(o);
					daoCollection.Add(dao);
					result = true;
				}
			}

			return result;
		}

        private static void SetForeignKey(ITypeFk fkDescriptor, object child, IDao parent)
        {
            ulong? parentId = parent.DbId;
            PropertyInfo? foreignKey = child.GetType().GetProperty(fkDescriptor.ForeignKeyProperty.Name);
            if (parentId == null || foreignKey == null || !foreignKey.CanWrite)
            {
                return;
            }
            Type keyType = Nullable.GetUnderlyingType(foreignKey.PropertyType) ?? foreignKey.PropertyType;
            foreignKey.SetValue(child, Convert.ChangeType(parentId.Value, keyType));
        }

        /// <summary>
        /// Set the collection values on the specified poco by copying them from the appropriate property of the specified dao.
        /// </summary>
        /// <param name="poco"></param>
        /// <param name="daoInstance"></param>
        /// <returns></returns>
        public bool SetPocoChildCollectionValues(object poco, IDao daoInstance)
        {
            List<ITypeFk> fkDescriptors = TypeSchema.ForeignKeys.Where(tfk => tfk.PrimaryKeyType == GetBaseType(poco.GetType())).ToList();
            bool result = false;
            foreach (TypeFk fkDescriptor in fkDescriptors)
            {
                Type arrayOrListType = fkDescriptor.CollectionProperty.PropertyType;
                PropertyInfo childCollectionDaoProperty = GetChildCollectionDaoPropertyForTypeFk(fkDescriptor);
                IEnumerable daoCollection = (IEnumerable)childCollectionDaoProperty.GetValue(daoInstance)!;
                if(!arrayOrListType.IsArray && arrayOrListType.IsEnumerable())
                {
                    SetPocoListFromDaoCollection(fkDescriptor, poco, daoCollection!);
                }
                else
                {
                    SetPocoArrayFromDaoCollection(fkDescriptor, poco, daoCollection!);
                }

            }
            return result;
        }

        
        /// <summary>
        /// Sets the cross reference properties from the specified poco wrapper to the specified dao instance.
        /// </summary>
        /// <param name="pocoWrapper"></param>
        /// <param name="daoInstance"></param>
        /// <returns></returns>
		public bool SetDaoXrefCollectionValues(object pocoWrapper, IDao daoInstance)
		{
			Type baseType = GetBaseType(pocoWrapper.GetType());
			Type daoType = GetDaoType(baseType);
            IHasUpdatedXrefCollectionProperties? xrefPropertyProvider = pocoWrapper as IHasUpdatedXrefCollectionProperties;
			bool result = false;
			HashSet<string> handledProperties = new HashSet<string>();
			if (xrefPropertyProvider != null)
			{
				handledProperties = new HashSet<string>(xrefPropertyProvider.UpdatedXrefCollectionProperties.Keys.ToList());
				xrefPropertyProvider.UpdatedXrefCollectionProperties.Keys.BackwardsEach(daoXrefPropertyName =>
				{
					PropertyInfo? daoXrefProperty = daoType.GetProperty(daoXrefPropertyName);
                    if(daoXrefProperty != null)
                    {
                        PropertyInfo pocoProperty = xrefPropertyProvider.UpdatedXrefCollectionProperties[daoXrefPropertyName];
                        bool valuesWereSet = SetDaoXrefCollectionValues(pocoWrapper, daoInstance, daoXrefProperty, pocoProperty);
                        if (result == false && valuesWereSet)
                        {
                            result = true;
                        }
                    }
				});
			}

			ITypeXref[] leftXrefs = TypeSchema.Xrefs.Where(xref => xref.Left.Equals(baseType)).ToArray();
			foreach (TypeXref leftXref in leftXrefs)
			{
				string daoXrefPropertyName = "{0}".Format(leftXref.Right.Name).Pluralize();
				if (!handledProperties.Contains(daoXrefPropertyName))
				{
					PropertyInfo? daoXrefProperty = daoType.GetProperty(daoXrefPropertyName);
					PropertyInfo pocoXrefProperty = leftXref.RightCollectionProperty;
					bool valuesWereSet = SetDaoXrefCollectionValues(pocoWrapper, daoInstance, daoXrefProperty!, pocoXrefProperty);
					if(result == false && valuesWereSet)
                    {
                        result = true;
                    }
				}
			}

			ITypeXref[] rightXrefs = TypeSchema.Xrefs.Where(xref => xref.Right.Equals(baseType)).ToArray();
			foreach (TypeXref rightXref in rightXrefs)
			{
				string daoXrefPropertyName = "{0}".Format(rightXref.Left.Name).Pluralize();
				if (!handledProperties.Contains(daoXrefPropertyName))
				{
					PropertyInfo daoXrefProperty = daoType.GetProperty(daoXrefPropertyName)!;
					PropertyInfo pocoProperty = rightXref.LeftCollectionProperty;
					bool valuesWereSet = SetDaoXrefCollectionValues(pocoWrapper, daoInstance, daoXrefProperty!, pocoProperty);
					if(result == false && valuesWereSet)
                    {
                        result = true;
                    }
				}
			}
			return result;
		}

        /// <summary>
        /// Sets the enumerable properties on the specified poco from the specified daoInstance.
        /// </summary>
        /// <param name="pocoWrapper"></param>
        /// <param name="daoInstance"></param>
        public void SetPocoXrefCollectionValues(object pocoWrapper, IDao daoInstance)
        {
            Type baseType = GetBaseType(pocoWrapper.GetType());
            Type daoType = GetDaoType(baseType);
            IHasUpdatedXrefCollectionProperties? xrefPropertyProvider = pocoWrapper as IHasUpdatedXrefCollectionProperties;
            HashSet<string> handledProperties = new HashSet<string>();
            if(xrefPropertyProvider != null)
            {
                handledProperties = new HashSet<string>(xrefPropertyProvider.UpdatedXrefCollectionProperties.Keys.ToList());
                xrefPropertyProvider.UpdatedXrefCollectionProperties.Keys.BackwardsEach(daoXrefPropertyName =>
                {
                    PropertyInfo? daoXrefProperty = daoType.GetProperty(daoXrefPropertyName);
                    if(daoXrefProperty != null)
                    {
                        PropertyInfo pocoXrefProperty = xrefPropertyProvider.UpdatedXrefCollectionProperties[daoXrefPropertyName];
                        SetPocoXrefValues(pocoWrapper, daoInstance, daoXrefProperty, pocoXrefProperty);
                    }
                });
            }

            ITypeXref[] leftXrefs = TypeSchema.Xrefs.Where(xref => xref.Left.Equals(baseType)).ToArray();

            foreach(TypeXref leftXref in leftXrefs)
            {
                string daoXrefPropertyName = leftXref.Right.Name.Pluralize();
                if (!handledProperties.Contains(daoXrefPropertyName))
                {
                    PropertyInfo daoXrefProperty = daoType.GetProperty(daoXrefPropertyName)!;
                    PropertyInfo pocoXrefProperty = leftXref.RightCollectionProperty;
                    if(daoXrefProperty != null && pocoXrefProperty != null)
                    {
                        SetPocoXrefValues(pocoWrapper, daoInstance, daoXrefProperty, pocoXrefProperty);
                    }
                }
            }

            ITypeXref[] rightXrefs = TypeSchema.Xrefs.Where(xref => xref.Right.Equals(baseType)).ToArray();

            foreach(TypeXref rightXref in rightXrefs)
            {
                string daoXrefPropertyName = rightXref.Left.Name.Pluralize();
                if (!handledProperties.Contains(daoXrefPropertyName))
                {
                    PropertyInfo daoXrefProperty = daoType.GetProperty(daoXrefPropertyName)!;
                    PropertyInfo pocoXrefProperty = rightXref.LeftCollectionProperty;
                    if(daoXrefProperty != null && pocoXrefProperty != null)
                    {
                        SetPocoXrefValues(pocoWrapper, daoInstance, daoXrefProperty, pocoXrefProperty);
                    }
                }
            }
        }

        public IEnumerable<TChildType> ForeignKeyCollectionLoader<TParentType, TChildType>(object poco) where TChildType : new() // this is used by generated code; JIT compiler can't tell
		{
			ITypeFk? fkDescriptor = TypeSchema.ForeignKeys.FirstOrDefault(tfk => tfk.PrimaryKeyType == typeof(TParentType) && tfk.ForeignKeyType == typeof(TChildType));

			if (fkDescriptor != null)
            {
                return LoadForeignKeyCollection<TChildType>(poco, fkDescriptor);
            }
            return new List<TChildType>();
		}

        /// <summary>
        /// Sets the properties that represent PrimaryKeys.
        /// </summary>
        /// <param name="pocoInstance"></param>
        public void SetParentProperties(object pocoInstance)
		{
			Type pocoType = GetBaseType(pocoInstance.GetType());
			foreach (TypeFk typeFk in TypeSchema.ForeignKeys.Where(fk => fk.ForeignKeyType == pocoType))
			{
				PropertyInfo parentInstanceProperty = pocoType.GetProperty(typeFk.PrimaryKeyType.Name)!;
				if (parentInstanceProperty != null && !parentInstanceProperty.GetGetMethod()!.IsVirtual)
				{
					object value = GetParentPropertyOfChild(pocoInstance, typeFk.PrimaryKeyType)!;
					parentInstanceProperty.SetValue(pocoInstance, value);
				}
			}
		}

		/// <summary>
		/// Get the instance of the parentType specified for the 
		/// specified dto instance
		/// </summary>
		/// <param name="pocoChild"></param>
		/// <param name="parentType"></param>
		/// <returns></returns>
		public object? GetParentPropertyOfChild(object pocoChild, Type parentType)
		{
			Type dtoType = GetWrapperType(pocoChild.GetType());
			if (dtoType != null)
			{
				string primaryIdPropertyName = "{0}Id".Format(parentType.Name);
				PropertyInfo primaryIdProperty = dtoType.GetProperty(primaryIdPropertyName)!;
				if (primaryIdProperty != null)
				{
					ulong idValue = (ulong)primaryIdProperty.GetValue(pocoChild)!;
					object parentDaoInstance = GetDaoInstanceById(parentType, idValue);
					if (parentDaoInstance != null)
					{
						object value = parentType.Construct();
						value.CopyProperties(parentDaoInstance);
						return value;
					}
				}
			}

			return null;
		}

        public T Construct<T>() where T : IAuditRepoData, new()
        {
            T result = new T();
            result.Created = DateTime.UtcNow;
            result.Modified = result.Created;
            return result;
        }

		/// <summary>
		/// Get the PropertyInfo that represents the parent object for the specified
		/// TypeFk
		/// </summary>
		/// <param name="typeFk"></param>
		/// <returns></returns>
		protected internal PropertyInfo GetParentDaoPropertyOfChildForTypeFk(TypeFk typeFk)
		{
			// ParentType.Name Of ForeignKeyProperty.Name
			Type foreignKeyDaoType = GetDaoType(typeFk.ForeignKeyType);
			string propertyName = string.Format("{0}Of{1}", foreignKeyDaoType.Name, typeFk.ForeignKeyProperty.Name);
			PropertyInfo parentPropertyOfChildForTypeFk = foreignKeyDaoType.GetProperty(propertyName)!;
			return parentPropertyOfChildForTypeFk;
		}

		/// <summary>
		/// Get the PropertyInfo that represents the child collection for the specified 
		/// TypeFk
		/// </summary>
		/// <param name="typeFk"></param>
		/// <returns></returns>
		protected internal PropertyInfo GetChildCollectionDaoPropertyForTypeFk(TypeFk typeFk)
		{
			Type primaryDaoType = GetDaoType(typeFk.PrimaryKeyType);
			Type foreignKeyDaoType = GetDaoType(typeFk.ForeignKeyType);
			string propertyName = string.Format("{0}By{1}", foreignKeyDaoType.Name.Pluralize(), typeFk.ForeignKeyProperty.Name);
			PropertyInfo childCollectionPropertyForTypeFk = primaryDaoType.GetProperty(propertyName)!;
			return childCollectionPropertyForTypeFk;
		}

        protected Dao GetDaoInstanceById(Type baseOrWrapperType, long id)
        {
            return GetDaoInstanceByMethod("GetById", baseOrWrapperType, (object)id);
        }

        protected Dao GetDaoInstanceById(Type baseOrWrapperType, ulong id)
        {
            return GetDaoInstanceByMethod("GetById", baseOrWrapperType, (object)id);
        }

		protected void SaveDaoInstance(Type dtoOrPocoType, object daoInstance)
		{
			MethodInfo? saveMethod = GetDaoType(dtoOrPocoType).GetMethod("Save", new Type[] { typeof(Database) });
            if(saveMethod != null)
            {
                try
                {
                    saveMethod.Invoke(daoInstance, new object[] { Database });
                }
                catch (Exception ex)
                {
                    LogAndThrow(ex, Logger);
                }
            }
            else
            {
                Logger.Info("'Save' method was not found on type ({0})", dtoOrPocoType?.FullName!);
            }
		}


        protected object SaveDaoInstanceProperties(object poco, Dao daoInstance)
		{
			Meta.SetUuid(poco);
            Meta.SetCuid(poco);
			daoInstance.CopyProperties(poco);
			daoInstance.Property("Database", Database);
			Type pocoType = GetBaseType(poco.GetType());
			SaveDaoInstance(pocoType, daoInstance);
            bool saveAgain = false;
            object wrapper = this.Wrap(pocoType, poco);
			if (SetDaoCollectionValues(wrapper, daoInstance))
			{
                saveAgain = true;
			}
            if(SetDaoXrefCollectionValues(wrapper, daoInstance))
            {
                saveAgain = true;
            }
            if (saveAgain)
            {
                daoInstance.ForceUpdate = true;
                SaveDaoInstance(pocoType, daoInstance);
            }
			
            return SetPocoInstanceProperties(wrapper, daoInstance);
		}
		
        protected object SetPocoInstanceProperties(object poco, Dao daoInstance)
        {
            Type pocoType = GetBaseType(poco.GetType());
            object wrapper = ConstructWrapper(pocoType);
            wrapper.CopyProperties(daoInstance);

            SetPocoChildCollectionValues(wrapper, daoInstance);
            SetPocoXrefCollectionValues(wrapper, daoInstance);
            
            return wrapper;
        }

        private IEnumerable<TChildType> LoadForeignKeyCollection<TChildType>(object poco, ITypeFk fkDescriptor) where TChildType : new()
        {
            List<TChildType> results = new List<TChildType>();
            string foreignKeyName = fkDescriptor.ForeignKeyProperty.Name;
            ulong parentId = GetIdValue(poco)!.Value;
            if (parentId <= 0)
            {
	            // this may be a create operation, which means that there is no parent id yet
                return results;
            }
            // TODO: review why the call to Dao.MapUlongToLong is necessary 
            // potentially extract this into a separate ForeignKeyCollectionLoader implementation
            QueryFilter filter = Bam.Data.Query.Where(foreignKeyName) == Dao.MapUlongToLong(parentId);
            Type childDaoType = GetDaoType(typeof(TChildType));
            MethodInfo whereMethod = childDaoType.GetMethod("Where", new Type[] { typeof(QueryFilter), typeof(IDatabase) })!;
            IEnumerable daoResults = (IEnumerable)whereMethod!.Invoke(null, new object[] { filter, Database })!;

            foreach (object dao in daoResults!)
            {
                Type wrapperType = GetWrapperType<TChildType>();
                TChildType value = wrapperType.Construct<TChildType>(this);
                value.CopyProperties(dao);
                results.Add(value);
            }

            return results;
        }

        private Dao GetDaoInstanceByUniversalIdentifier(Type baseOrWrapperType, string uuid)
        {
            return GetDaoInstanceByMethod("GetByUuid", baseOrWrapperType, (object)uuid);
        }

        private Dao GetDaoInstanceByMethod(string methodName, Type baseOrWrapperType, object parameter)
        {
            Type pocoType = GetBaseType(baseOrWrapperType);
            Type daoType = GetDaoType(pocoType);
            MethodInfo getterMethod = daoType.GetMethod(methodName, new Type[] { parameter.GetType(), typeof(Database) })!;
            object daoResult = getterMethod.Invoke(null, new object[] { parameter, Database })!;
            if (daoResult == null)
            {
                return null!;
            }
            return (Dao)daoResult;
        }

        private bool SetDaoXrefCollectionValues(object poco, IDao daoInstance, PropertyInfo daoXrefProperty, PropertyInfo pocoXrefProperty)
        {
            bool result = false;
            IEnumerable values = (IEnumerable)pocoXrefProperty.GetValue(poco)!;
            if (values != null)
            {
                IAddable daoXrefCollection = (IAddable)daoXrefProperty.GetValue(daoInstance)!;
                daoXrefCollection!.Clear(daoInstance.Database);
                foreach (object o in values)
                {
                    Meta.SetUuid(o);
                    Meta.SetCuid(o);
                    Dao dao = GetDaoType(o.GetType()).Construct<Dao>();
                    dao.CopyProperties(o);
                    daoXrefCollection.Add(dao);
                    result = true;
                }
            }
            return result;
        }

        private void SetPocoXrefValues(object poco, IDao daoInstance, PropertyInfo daoXrefProperty, PropertyInfo pocoXrefProperty)
        {
            IEnumerable? daos = (IEnumerable?)daoXrefProperty.GetValue(daoInstance);
            if (daos != null)
            {
                if (!pocoXrefProperty.PropertyType.IsArray && pocoXrefProperty.PropertyType.IsEnumerable())
                {
                    SetPocoXrefListValues(poco, daos, pocoXrefProperty);
                }
                else
                {
                    SetPocoXrefArrayValues(poco, daos, pocoXrefProperty);
                }
            }
        }

        private void SetPocoXrefArrayValues(object poco, IEnumerable daos, PropertyInfo pocoXrefProperty)
        {
            Array? arr = pocoXrefProperty.GetValue(poco) as Array;
            Type? itemType = pocoXrefProperty.GetEnumerableType();
            if (arr != null && itemType != null)
            {
                int index = 0;
                foreach (object dao in daos)
                {
                    object item = itemType.Construct();
                    item.CopyProperties(dao);
                    arr.SetValue(item, index++);
                }
            }
        }

        private void SetPocoXrefListValues(object poco, IEnumerable daos, PropertyInfo pocoXrefProperty)
        {
            IList list = (IList)pocoXrefProperty.PropertyType.Construct();
            Type? itemType = pocoXrefProperty.GetEnumerableType();
            foreach (object dao in daos)
            {
                object item = itemType!.Construct();
                item.CopyProperties(dao);
                list.Add(item);
            }
            pocoXrefProperty.SetValue(poco, list);
        }

        private void SetPocoArrayFromDaoCollection(TypeFk fkDescriptor, object poco, IEnumerable daoCollection)
        {
            Array arr = (Array)fkDescriptor.CollectionProperty.PropertyType.Construct();
            int index = 0;
            foreach (object dao in daoCollection)
            {
                object child = fkDescriptor.ForeignKeyType.Construct();
                child.CopyProperties(dao);
                arr.SetValue(child, index++);
            }
            fkDescriptor.CollectionProperty.SetValue(poco, arr);
        }

        private void SetPocoListFromDaoCollection(TypeFk fkDescriptor, object poco, IEnumerable daoCollection)
        {
            IList list = (IList)fkDescriptor.CollectionProperty.PropertyType.Construct();
            foreach (object dao in daoCollection)
            {
                object child = fkDescriptor.ForeignKeyType.Construct();
                child.CopyProperties(dao);
                list.Add(child);
            }
            fkDescriptor.CollectionProperty.SetValue(poco, list);
        }

        private static QueryFilter CreateQueryFilter(Dictionary<string, object> queryArguments)
        {
            Args.ThrowIf<ArgumentException>(queryArguments.Count == 0, "No query parameters specified");

            string first = queryArguments.Keys.First();
            QueryFilter filter = new QueryFilter(first) == Filter.Value(queryArguments[first]); // This uses operator overrides defined on QueryFilter to create the filter.  See QueryFilter.cs.
            if (queryArguments.Keys.Count > 1)
            {
                queryArguments.Keys.Rest(1, property =>
                {
	                object propertyValue = queryArguments[property];
	                if (propertyValue is ulong ulongPropertyValue)
	                {
		                propertyValue = Dao.MapUlongToLong(ulongPropertyValue);
	                }
                    filter.And(new QueryFilter(property) == Filter.Value(propertyValue));
                });
            }
            return filter;
        }

        private object CreateWrapperCopy(Type objectType, Dao daoInstance)
        {
            object pocoWrapper = ConstructWrapper(objectType);
            pocoWrapper.CopyProperties(daoInstance);
            SetParentProperties(pocoWrapper);
            return SetPocoInstanceProperties(pocoWrapper, daoInstance);
        }

        private void WarnRetrieveAll<T>() where T : class, new()
        {
            Type type = typeof(T);
            WarnRetrieveAll(type);
        }

        private void WarnRetrieveAll(Type type)
        {
            string msgSignature = "Use of this method ({0}) can have a potential detrimental performance hit because it will retrieve all records for type ({1})";
            string[] messageArgs = new string[] { "RetrieveAll", type.Name };
            Logger.AddEntry(msgSignature, LogEventType.Warning, messageArgs);
            if (WarningsAsErrors)
            {
                string message = string.Format(msgSignature, messageArgs);
                message = string.Format("{0}\r\n\r\nTo suppress this exception set WarningsAsErrors to false", message);
                Args.Throw<InvalidOperationException>(message);
            }
        }

        /// <summary>
        /// The exception a caller should see: the inner exception of a <see cref="TargetInvocationException"/> (the generated
        /// DAO's methods are called by reflection), otherwise the exception itself.
        /// </summary>
        private static Exception Unwrap(Exception ex)
        {
            return ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
        }

        /// <summary>
        /// Logs the exception and rethrows it. A reflective <c>Save</c> wraps the database's exception in a
        /// <see cref="TargetInvocationException"/>; the inner exception is rethrown with its original stack trace, so callers
        /// (<see cref="Create(Type, object)"/>, <see cref="Update(Type, object)"/>) see the database error, record it in
        /// <c>LastException</c> and report the failure instead of returning a POCO for a row that was never stored
        /// (bam.data.repositories#26).
        /// </summary>
        private static void LogAndThrow(Exception ex, ILogger logger)
        {
            logger = logger ?? Log.Default!;
            string message = ex.Message;
            string innerMessage = "NA";
            string signature = "ExceptionMessage::{0}::InnerExceptionMessage::{1}";
            Exception e = ex;
            if(ex is TargetInvocationException && ex.InnerException != null)
            {
                e = ex.InnerException;
                innerMessage = ex.InnerException.Message;
            }
            else if (ex.InnerException != null)
            {
                innerMessage = ex.InnerException.Message;
            }
            logger!.AddEntry(signature, e, message, innerMessage);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw();
        }
    }
}
