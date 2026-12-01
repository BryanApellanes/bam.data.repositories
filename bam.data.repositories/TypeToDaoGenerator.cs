/*
	Copyright © Bryan Apellanes 2015  
*/

using System.ComponentModel;
using System.Data;
using System.Dynamic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml;
using Bam.Data.Schema;
using Bam.Analytics;
using Bam.Logging;
using Bam.Services;
using Newtonsoft.Json;

namespace Bam.Data.Repositories
{
    /// <summary>
    /// A class used to generate data access objects from CLR types.
    /// </summary>
    [Serializable]
    public class TypeToDaoGenerator : Loggable, IGeneratesDaoAssembly, IHasTypeSchemaTempPathProvider, ISourceGenerator
    {
        IDaoGenerator _daoGenerator;
        IWrapperGenerator _wrapperGenerator = null!;
        ISchemaProvider _schemaProvider;
        HashSet<Assembly> _additionalReferenceAssemblies;
        HashSet<Type> _additionalReferenceTypes;

        public TypeToDaoGenerator(ISchemaProvider schemaProvider, IDaoGenerator daoGenerator, IWrapperGenerator? wrapperGenerator = null, ILogger? logger = null)
        {
            _baseNamespace = DataNamespaces.DefaultBaseNamespace;

            _schemaProvider = schemaProvider;

            _daoGenerator = daoGenerator;
            _daoGenerator.Namespace = this.DaoNamespace;

            if (wrapperGenerator != null)
            {
                _wrapperGenerator = wrapperGenerator;
                _wrapperGenerator.WrapperNamespace = this.WrapperNamespace;
                _wrapperGenerator.DaoNamespace = this.DaoNamespace;
            }
            
            _types = new HashSet<Type>();
            _additionalReferenceAssemblies = new HashSet<Assembly>();
            _additionalReferenceTypes = new HashSet<Type>();

            SetTempPathProvider();
            SubscribeToSchemaWarnings();
            if (logger != null)
            {
                _schemaProvider.Subscribe(logger);
                base.Subscribe(logger);
            }
        }

        protected virtual void SetWrapperGenerator(IWrapperGenerator? wrapperGenerator)
        {
            if(wrapperGenerator != null)
            {
                _wrapperGenerator = wrapperGenerator;
                _wrapperGenerator.WrapperNamespace = this.WrapperNamespace;
                _wrapperGenerator.DaoNamespace = this.DaoNamespace;
            }
        }

        [Inject]
        public IDaoGenerator DaoGenerator
        {
            get => _daoGenerator;
            set => _daoGenerator = value;
        }

        [Inject]
        public IWrapperGenerator WrapperGenerator
        {
            get => _wrapperGenerator;
            set => _wrapperGenerator = value;
        }

        protected ISchemaProvider SchemaProvider
        {
            get => _schemaProvider;
            set => _schemaProvider = value;
        }

        /// <summary>
        /// A filter function used to exclude anonymous types
        /// that were created by the use of lambda functions from 
        /// having dao types generated.
        /// </summary>
        public static Func<Type, bool> ClrDaoTypeFilter
        {
            get
            {
                return (t) => !t.IsAbstract && !t.HasCustomAttributeOfType<CompilerGeneratedAttribute>()
                && t.Attributes != (
                        TypeAttributes.NestedPrivate |
                        TypeAttributes.Sealed |
                        TypeAttributes.Serializable |
                        TypeAttributes.BeforeFieldInit
                    );
            }
        }

        public bool CheckIdField { get; set; }

        string _baseNamespace;

        /// <summary>
        /// The namespace containing POCO types to generate dao types for.  Setting 
        /// the BaseNamespace also sets the DaoNamespace and WrapperNamespace.
        /// </summary>
        public string BaseNamespace
        {
            get => _baseNamespace;
            set
            {
                _baseNamespace = value;
                _daoGenerator.Namespace = DaoNamespace;
                _wrapperGenerator.WrapperNamespace = WrapperNamespace;
                _wrapperGenerator.DaoNamespace = DaoNamespace;
            }
        }

        string _daoNamespace = null!;
        public string DaoNamespace
        {
            get => _daoNamespace ?? $"{_baseNamespace}.Dao";
            set
            {
                _daoNamespace = value;
                _daoGenerator.Namespace = _daoNamespace;
                _wrapperGenerator.DaoNamespace = _daoNamespace;
            }
        }

        string _wrapperNamespace = null!;
        public string WrapperNamespace
        {
            get => _wrapperNamespace ?? $"{_baseNamespace}.Wrappers";
            set
            {
                _wrapperNamespace = value;
                _wrapperGenerator.WrapperNamespace = _wrapperNamespace;                
            }
        }

        string _schemaName = null!;
        bool _schemaNameSet;

        /// <summary>
        /// The schema name. Unless set explicitly, it is derived from the hash of the registered types and follows them:
        /// <see cref="AddType"/> invalidates it, so a name read before any type was added (as <c>DaoRepository</c>'s
        /// constructor does) never sticks to the empty set and makes unrelated repositories share one DAO assembly
        /// (bam.data.repositories#25).
        /// </summary>
        public string SchemaName
        {
            get
            {
                if (_schemaNameSet)
                {
                    return _schemaName;
                }
                if (_types.Count == 0)
                {
                    return $"_{_types.ToInfoHash()}_Dao";
                }
                if (string.IsNullOrEmpty(_schemaName))
                {
                    _schemaName = $"_{_types.ToInfoHash()}_Dao";
                }

                return _schemaName;
            }
            set
            {
                _schemaName = value;
                _schemaNameSet = !string.IsNullOrEmpty(value);
                ResetSchemaDefinition();
            }
        }

        HashSet<Type> _types;
        public Type[] Types => _types.ToArray();

        public bool KeepSource { get; set; }

        public void AddTypes(IEnumerable<Type> types)
        {
            foreach (Type type in types)
            {
                AddType(type);
            }
        }

        public void AddType(Type type)
        {
            if (!ClrDaoTypeFilter(type))
                return;

            if (type.GetProperty("Id") == null &&
                !type.HasCustomAttributeOfType<KeyAttribute>() &&
                CheckIdField)
            {
                throw new NoIdPropertyException(type);
            }

            if (type.HasEnumerableOfMe(type))
            {
                throw new NotSupportedException($"Storable types cannot have enumerable properties that are of the same type as themselves: ({type?.FullName})");
            }

            AddAdditionalReferenceAssemblies(new TypeInheritanceDescriptor(type));
            CustomAttributeTypeDescriptor attrs = new CustomAttributeTypeDescriptor(type);
            attrs.AttributeTypes.Each(attrType => AddAdditionalReferenceAssemblies(new TypeInheritanceDescriptor(attrType)));
            if (_types.Add(type))
            {
                if (!_schemaNameSet)
                {
                    _schemaName = null!;
                }
                ResetSchemaDefinition();
            }
        }

        public void AddReferenceAssembly(Assembly assembly)
        {
            _additionalReferenceAssemblies.Add(assembly);
        }

        private void AddAdditionalReferenceAssemblies(TypeInheritanceDescriptor typeInheritanceDescriptor)
        {
            if (!_additionalReferenceTypes.Contains(typeInheritanceDescriptor.Type))
            {
                AddAdditionalReferenceAssemblies(typeInheritanceDescriptor.Type);
                foreach (TypeTable type in typeInheritanceDescriptor.Chain)
                {
                    AddAdditionalReferenceAssemblies(type.Type);
                }
            }
        }
        private void AddAdditionalReferenceAssemblies(Type type)
        {
            if (!_additionalReferenceTypes.Contains(type))
            {
                _additionalReferenceAssemblies.Add(type.Assembly);
                foreach (MethodInfo method in type.GetMethods())
                {
                    _additionalReferenceAssemblies.Add(method.ReturnType.Assembly);
                    foreach (System.Reflection.ParameterInfo parameter in method.GetParameters())
                    {
                        _additionalReferenceAssemblies.Add(parameter.ParameterType.Assembly);
                    }
                }
                foreach (PropertyInfo property in type.GetProperties())
                {
                    _additionalReferenceAssemblies.Add(property.PropertyType.Assembly);
                }
                foreach (ConstructorInfo ctor in type.GetConstructors())
                {
                    foreach (System.Reflection.ParameterInfo parameter in ctor.GetParameters())
                    {
                        _additionalReferenceAssemblies.Add(parameter.ParameterType.Assembly);
                    }
                }
            }
        }

        public Assembly GetDaoAssembly(bool useExisting = true)
        {
            GeneratedDaoAssemblyInfo? info = GeneratedAssemblies.GetGeneratedAssemblyInfo(SchemaName) as GeneratedDaoAssemblyInfo;
            if (info == null)
            {
                TypeSchema typeSchema = DaoSchemaDefinitionCreateResult.TypeSchema;
                IDaoSchemaDefinition schemaDef = DaoSchemaDefinitionCreateResult.DaoSchemaDefinition;
                string schemaName = schemaDef.Name;
                string schemaHash = typeSchema.Hash;
                info = new GeneratedDaoAssemblyInfo(schemaName, typeSchema, schemaDef);

                // check for the info file
                if (info.InfoFileExists && useExisting) // load it from file if it exists
                {
                    info = info.InfoFilePath.FromJsonFile<GeneratedDaoAssemblyInfo>();
                    if (info.TypeSchemaHash == null || !info.TypeSchemaHash.Equals(schemaHash)) // regenerate if the hashes don't match
                    {
                        ReportDiff(info, typeSchema);
                        GenerateOrThrow(schemaDef, typeSchema);
                    }
                    else
                    {
                        GeneratedAssemblies.SetAssemblyInfo(schemaName, info);
                    }
                }
                else
                {
                    GenerateOrThrow(schemaDef, typeSchema);
                }

                info = GeneratedAssemblies.GetGeneratedAssemblyInfo(SchemaName) as GeneratedDaoAssemblyInfo;
            }

            return info!.GetAssembly();
        }

        DaoSchemaDefinitionCreateResult _schemaDefinitionCreateResult = null!;
        object _schemaDefinitionCreateResultLock = new object();

        /// <summary>
        /// Drops the cached schema definition so the next read is built from the current types and name. Called whenever
        /// either changes, so the definition's name never disagrees with <see cref="SchemaName"/>.
        /// </summary>
        private void ResetSchemaDefinition()
        {
            lock (_schemaDefinitionCreateResultLock)
            {
                _schemaDefinitionCreateResult = null!;
            }
        }
        public DaoSchemaDefinitionCreateResult DaoSchemaDefinitionCreateResult
        {
            get
            {
                return _schemaDefinitionCreateResultLock.DoubleCheckLock(ref _schemaDefinitionCreateResult, () => CreateSchemaDefinition(SchemaName));
            }
        }

        [Verbosity(VerbosityLevel.Error, SenderMessageFormat = "Failed to generate DaoAssembly for {SchemaName}:\r\n {Message}")]
        public event EventHandler GenerateDaoAssemblyFailed = null!;

        [Verbosity(VerbosityLevel.Information, SenderMessageFormat = "{Message}")]
        public event EventHandler GenerateDaoAssemblySucceeded = null!;

        public string TempPath { get; set; } = null!;

        public string Message { get; set; } = null!;

        [Verbosity(VerbosityLevel.Warning, SenderMessageFormat = "Couldn't delete folder {TempPath}:\r\nMessage: {Message}")]
        public event EventHandler DeleteDaoTempFailed = null!;

        public Func<IDaoSchemaDefinition, ITypeSchema, string> TypeSchemaTempPathProvider { get; set; } = null!;

        /// <summary>
        /// The event that is raised when a difference is detected in a previous run of the generator.
        /// </summary>
        [Verbosity(VerbosityLevel.Warning, SenderMessageFormat = "TypeSchema difference detected\r\n {OldInfoString} \r\n *** \r\n {NewInfoString}")]
        public event EventHandler SchemaDifferenceDetected = null!;
        public string OldInfoString { get; set; } = null!;
        public string NewInfoString { get; set; } = null!;

        /// <summary>
        /// Warnings related to the type definitions, see TypeSchemaWarnings enum for possible warnings.
        /// </summary>
        public HashSet<ITypeSchemaWarning> TypeSchemaWarnings => DaoSchemaDefinitionCreateResult.TypeSchemaWarnings;
        public bool MissingColumns => DaoSchemaDefinitionCreateResult.MissingColumns;
        public SchemaWarnings Warnings => DaoSchemaDefinitionCreateResult.Warnings;

        public virtual bool WarningsAsErrors
        {
            get; set;
        }

        [Verbosity(VerbosityLevel.Warning, EventArgsMessageFormat = "{Warning}: ParentType={ParentType}, ForeignKeyType={ForeignKeyType}")]
        public event EventHandler TypeSchemaWarning = null!;

        [Verbosity(VerbosityLevel.Warning, SenderMessageFormat = "Missing {PropertyType} property: {ClassName}.{PropertyName}")]
        public event EventHandler SchemaWarning = null!;
        
        protected internal void EmitWarnings()
        {
            if (MissingColumns)
            {
                if (this.Warnings.MissingForeignKeyColumns.Length > 0)
                {
                    foreach (ForeignKeyColumn fk in this.Warnings.MissingForeignKeyColumns)
                    {
                        DaoRepositorySchemaWarningEventArgs drswea = GetEventArgs(fk);
                        FireEvent(SchemaWarning, drswea);
                    }
                }
                if (this.Warnings.MissingKeyColumns.Length > 0)
                {
                    foreach (KeyColumn keyColumn in this.Warnings.MissingKeyColumns)
                    {
                        DaoRepositorySchemaWarningEventArgs drswea = GetEventArgs(keyColumn);
                        FireEvent(SchemaWarning, drswea);
                    }
                }
            }

            if (TypeSchemaWarnings.Count > 0)
            {
                foreach (TypeSchemaWarning warning in TypeSchemaWarnings)
                {
                    FireEvent(TypeSchemaWarning, warning.ToEventArgs());
                }
            }
        }

        public void ThrowWarningsIfWarningsAsErrors()
        {
            if (MissingColumns && WarningsAsErrors)
            {
                if (this.Warnings.MissingForeignKeyColumns.Length > 0)
                {
                    List<string> missingColumns = new List<string>();
                    foreach (ForeignKeyColumn fk in this.Warnings.MissingForeignKeyColumns)
                    {
                        DaoRepositorySchemaWarningEventArgs drswea = GetEventArgs(fk);
                        missingColumns.Add("{ClassName}.{PropertyName}".NamedFormat(drswea));
                    }
                    throw new MissingForeignKeyPropertyException(missingColumns);
                }
                if (this.Warnings.MissingKeyColumns.Length > 0)
                {
                    List<string> classNames = new List<string>();
                    foreach (KeyColumn k in this.Warnings.MissingKeyColumns)
                    {
                        DaoRepositorySchemaWarningEventArgs drswea = GetEventArgs(k);
                        classNames.Add(k.TableClassName);
                    }
                    throw new NoIdPropertyException(classNames);
                }
            }

            if (TypeSchemaWarnings.Count > 0 && WarningsAsErrors)
            {
                // Account for whether the CompositeKeyMap type was added so that the CompositeKey can be mapped to 
                // an object Cuid
                if (TypeSchemaWarnings.Count == 1)
                {
                    ITypeSchemaWarning? warning = TypeSchemaWarnings.FirstOrDefault();
                    if (warning?.Warning == Schema.TypeSchemaWarnings.DifferentTypeNamespacesFound && Types.Contains(typeof(CompositeKeyMap)))
                    {
                        return;
                    }
                }
                throw new TypeSchemaException(TypeSchemaWarnings.ToArray());
            }
        }

        /// <summary>
        /// Create a SchemaDefinitionCreateResult for the types currently
        /// added to the TypeDaoGenerator
        /// </summary>
        /// <param name="schemaName"></param>
        /// <returns></returns>
        protected internal DaoSchemaDefinitionCreateResult CreateSchemaDefinition(string? schemaName = null)
        {
            return _schemaProvider.CreateDaoSchemaDefinition(_types, schemaName);
        }

        protected internal virtual bool GenerateDaoAssembly(ITypeSchema typeSchema, out Exception compilationEx)
        {
            try
            {
                compilationEx = null!;
                IDaoSchemaDefinition schema = DaoSchemaDefinitionCreateResult.DaoSchemaDefinition;
                string assemblyName = $"{schema.Name}.dll";

                string writeSourceTo = TypeSchemaTempPathProvider(schema, typeSchema);
                byte[] binaryAssembly = GenerateAndCompile(assemblyName, writeSourceTo);
                Assembly assembly = Assembly.Load(binaryAssembly);
                GeneratedDaoAssemblyInfo info = new GeneratedDaoAssemblyInfo(schema.Name, assembly)
                {
                    TypeSchema = typeSchema,
                    SchemaDefinition = schema,
                    AssemblyBytes = binaryAssembly
                };
                info.Save();

                GeneratedAssemblies.SetAssemblyInfo(schema.Name, info);

                Message = "Type Dao Generation completed successfully";
                FireEvent(GenerateDaoAssemblySucceeded, new GenerateDaoAssemblyEventArgs(info));

                TryDeleteDaoTemp(writeSourceTo);

                return true;
            }
            catch(RoslynCompilationException rex)
            {
                Message = rex.GetMessageAndStackTrace();
                compilationEx = rex;
                FireGenerateDaoAssemblyFailed(rex);
                return false;
            }
        }

        protected void FireGenerateDaoAssemblySucceeded(GenerateDaoAssemblyEventArgs args)
        {
            FireEvent(GenerateDaoAssemblySucceeded, args);
        }
        
        protected void FireGenerateDaoAssemblyFailed(Exception? ex = null)
        {
            FireEvent(GenerateDaoAssemblyFailed, new GenerateDaoAssemblyEventArgs(ex));
        }
        
        protected internal byte[] GenerateAndCompile(string assemblyNameToCreate, string writeSourceTo)
        {
            TryDeleteDaoTemp(writeSourceTo);
            GenerateSource(writeSourceTo);

            return Compile(assemblyNameToCreate, writeSourceTo);
        }

        /// <summary>
        /// Generate source code for the current set of types
        /// </summary>
        /// <param name="writeSourceTo"></param>
        public virtual void GenerateSource(string writeSourceTo)
        {
            EmitWarnings();
            ThrowWarningsIfWarningsAsErrors();
            GenerateDaos(DaoSchemaDefinitionCreateResult.DaoSchemaDefinition, writeSourceTo);
            GenerateWrappers(DaoSchemaDefinitionCreateResult.TypeSchema, writeSourceTo);
        }

        protected internal void GenerateDaos(IDaoSchemaDefinition schema, string writeSourceTo)
        {
            _daoGenerator.Generate(schema, writeSourceTo);
        }

        protected internal void GenerateWrappers(TypeSchema schema, string writeSourceTo)
        {
            _wrapperGenerator.Generate(schema, writeSourceTo);
        }

        protected internal byte[] Compile(string assemblyNameToCreate, string writeSourceTo)
        {
            RoslynCompiler compiler = new RoslynCompiler();
            compiler.AddMetadataReferenceResolver(new TypeSchemaMetadataReferenceResolver(DaoSchemaDefinitionCreateResult.TypeSchema));
            compiler.AddMetadataReferenceResolver(new DaoGeneratorMetadataReferenceResolver());
            compiler.AddMetadataReferenceResolver(new StaticAssemblyListReferencePackMetadataReferenceResolver("System.Xml.ReaderWriter"));
            return compiler.CompileDirectories(assemblyNameToCreate, new DirectoryInfo[] { new DirectoryInfo(writeSourceTo) });
        }

        protected HashSet<string> GetReferenceAssemblies()
        {
            HashSet<string> references = GetDefaultReferenceAssemblies();
            // assemblies with no file (loaded from bytes) cannot be referenced by path and are skipped
            _additionalReferenceAssemblies.Each(asm =>
            {
                if (!asm.TryGetFileInfo(out FileInfo? assemblyInfo))
                {
                    return;
                }

                if (references.Contains(assemblyInfo.Name))
                {
                    references.Remove(assemblyInfo.Name); // removes System.Core.dll if it is later referenced by full path
                }

                references.Add(assemblyInfo.FullName);
            });
            DaoSchemaDefinitionCreateResult.TypeSchema.Tables.Each(type =>
            {
                AssemblyFileReferences.TryAdd(references, type.Assembly);
                CustomAttributeTypeDescriptor attrTypes = new CustomAttributeTypeDescriptor(type);
                attrTypes.AttributeTypes.Each(attrType => AssemblyFileReferences.TryAdd(references, attrType.Assembly));
            });
            AssemblyFileReferences.TryAdd(references, typeof(DaoRepository).Assembly);
            return references;
        }

        protected virtual HashSet<string> GetDefaultReferenceAssemblies()
        {
            HashSet<string> references = AssemblyFileReferences.FromAssemblies(DefaultAssembliesToReference);
            AssemblyFileReferences.TryAdd(references, typeof(JsonIgnoreAttribute).Assembly);
            AssemblyFileReferences.TryAdd(references, typeof(Qi.Qi).Assembly);
            return references;
        }

        private static DaoRepositorySchemaWarningEventArgs GetEventArgs(KeyColumn keyColumn)
        {
            string className = keyColumn.TableClassName;
            DaoRepositorySchemaWarningEventArgs drswea = new DaoRepositorySchemaWarningEventArgs { ClassName = className, PropertyName = "Id", PropertyType = "key column" };
            return drswea;
        }
        private static DaoRepositorySchemaWarningEventArgs GetEventArgs(ForeignKeyColumn fk)
        {
            string referencingClassName = fk.ReferencingClass.EndsWith("Dao") ? fk.ReferencingClass.Truncate(3) : fk.ReferencingClass;
            string propertyName = fk.PropertyName;
            DaoRepositorySchemaWarningEventArgs drswea = new DaoRepositorySchemaWarningEventArgs { ClassName = referencingClassName, PropertyName = propertyName, PropertyType = "foreign key" };
            return drswea;
        }
        private void GenerateOrThrow(IDaoSchemaDefinition schema, TypeSchema typeSchema)
        {
            string tempPath = TypeSchemaTempPathProvider(schema, typeSchema);
            if (Directory.Exists(tempPath))
            {
                string newPath = tempPath.GetNextDirectoryName();
                Directory.Move(tempPath, newPath);
            }
            if (!GenerateDaoAssembly(typeSchema, out Exception compilationException))
            {
                throw new DaoGenerationException(SchemaName, typeSchema.Hash, Types.ToArray(), compilationException);
            }
        }

        protected internal bool TryDeleteDaoTemp(string writeSourceTo)
        {
            if (!KeepSource)
            {
                try
                {
                    TempPath = writeSourceTo;
                    if (Directory.Exists(writeSourceTo))
                    {
                        Directory.Delete(writeSourceTo, true);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    Message = ex.Message;
                    if (!string.IsNullOrEmpty(ex.StackTrace))
                    {
                        Message = $"{Message}\r\nStackTrace: {ex.StackTrace}";
                    }
                    FireEvent(DeleteDaoTempFailed, EventArgs.Empty);
                    return false;
                }
            }
            return false;
        }

        private void ReportDiff(GeneratedDaoAssemblyInfo info, TypeSchema typeSchema)
        {
            OldInfoString = info.TypeSchemaInfo ?? string.Empty;
            NewInfoString = typeSchema.ToString();
            DiffReport diff = DiffReport.Create(OldInfoString, NewInfoString);
            
            FireEvent(SchemaDifferenceDetected, new SchemaDifferenceEventArgs { GeneratedDaoAssemblyInfo = info, TypeSchema = typeSchema, DiffReport = diff });
        }

        private void SubscribeToSchemaWarnings()
        {
            _schemaProvider.Subscribe(VerbosityLevel.Warning, (l, a) =>
            {
                FireEvent(TypeSchemaWarning, l, a);
            });
        }
        
        // TODO: encapsulate this functionality and inject
        private void SetTempPathProvider()
        {
            TypeSchemaTempPathProvider = (schemaDef, typeSchema) =>
                System.IO.Path.Combine(RuntimeSettings.GenDir, "DaoTemp_{0}".Format(schemaDef.Name));
        }
        static Assembly[] _defaultAssembliesToReference = new Assembly[] { };
        public static Assembly[] DefaultAssembliesToReference // TODO: move this to TypeToDaoGenerator
        {
            get
            {
                if (_defaultAssembliesToReference.Length == 0)
                {
                    HashSet<Assembly> defaultAssemblies = new HashSet<Assembly>
                    {
                        typeof(DynamicObject).Assembly,
                        typeof(XmlDocument).Assembly,
                        typeof(DataTable).Assembly,
                        typeof(object).Assembly,
                        typeof(JsonWriter).Assembly,
                        typeof(Enumerable).Assembly,
                        typeof(MarshalByValueComponent).Assembly,
                        typeof(IComponent).Assembly,
                        typeof(IServiceProvider).Assembly,
                        Assembly.GetExecutingAssembly()
                    };
                    _defaultAssembliesToReference = defaultAssemblies.ToArray();
                }
                
                return _defaultAssembliesToReference;
            }
        }
    }
}
