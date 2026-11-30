using System.Reflection;

namespace Bam.Data.Repositories
{
    internal static class CompositeKeyHashProvider
    {
        public static ulong GetDeterministicId(object instance)
        {
            Args.ThrowIfNull(instance, "instance");
            string[] compositeKeyProperties = GetCompositeKeyProperties(instance.GetType());
            return GetULongKeyHash(instance, instance.Property("PropertyDelimiter")?.ToString().Or("\r\n")!, compositeKeyProperties);
        }
        
        /// <summary>
        /// Gets the sorted names of the properties that make up the specified type's composite key: the properties the
        /// type (or a base below <see cref="RepoData"/>) adorns with <see cref="CompositeKeyAttribute"/>.
        /// </summary>
        /// <remarks>
        /// <see cref="RepoData"/> adorns its own <see cref="RepoData.Uuid"/> and <see cref="RepoData.Cuid"/>, which are
        /// random per instance. They are the key only for a type that declares no key of its own; when a type declares
        /// one, they are left out, so two instances with the same declared values have the same key
        /// (bam.data.repositories#20). Including them made every instance's key unique, so <c>LoadByKey</c> and
        /// <c>SaveByKey</c> could never match a stored row.
        /// </remarks>
        /// <param name="type">The type whose key properties to get.</param>
        /// <returns>The key property names, sorted.</returns>
        public static string[] GetCompositeKeyProperties(Type type)
        {
            PropertyInfo[] adorned = type.GetPropertiesWithAttributeOfType<CompositeKeyAttribute>();
            PropertyInfo[] declared = adorned.Where(pi => pi.DeclaringType != typeof(RepoData)).ToArray();
            List<string> props = (declared.Length > 0 ? declared : adorned).Select(pi => pi.Name).ToList();
            Args.ThrowIf(props.Count == 0, $"No properties adorned with {nameof(CompositeKeyAttribute)} defined on type ({0})", type.Name);
            props.Sort();
            return props.ToArray();
        }

        public static string GetStringKeyHash(object instance, HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            Args.ThrowIfNull(instance);
            return GetStringKeyHash(instance, "\r\n", GetCompositeKeyProperties(instance.GetType()), algorithm);
        }

        public static string GetStringKeyHash(object instance, string propertyDelimiter, HashAlgorithms algorithm)
        {
            Args.ThrowIfNull(instance);
            return GetStringKeyHash(instance, propertyDelimiter, GetCompositeKeyProperties(instance.GetType()),
                algorithm);
        }

        public static string GetStringKeyHash(object instance, Func<object, string[]> propertyNameSelector, HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            Args.ThrowIfNull(instance);
            return GetStringKeyHash(instance, "\r\n", propertyNameSelector(instance), algorithm);
        }
        
        public static string GetStringKeyHash(object instance, string propertyDelimiter, string[] compositeKeyProperties, HashAlgorithms algorithm)
        {
            CheckArgs(instance, compositeKeyProperties);
            return string.Join(propertyDelimiter, compositeKeyProperties.Select(prop => instance.Property(prop)))
                .HashHexString(algorithm);
        }

        public static string GetStringKeyHash(object instance, string[] properties, Func<object, string[], string> instanceStringifier, HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            CheckArgs(instance, properties);
            return instanceStringifier(instance, properties).HashHexString(algorithm);
        }
        
        internal static int GetIntKeyHash(object instance, string propertyDelimiter, string[] compositeKeyProperties)
        {
            CheckArgs(instance, compositeKeyProperties);
            return string.Join(propertyDelimiter, compositeKeyProperties.Select(prop => instance.Property(prop))).ToSha256Int();
        }

        internal static long GetLongKeyHash(object instance, string propertyDelimiter, string[] compositeKeyProperties)
        {
            CheckArgs(instance, compositeKeyProperties);
            return string.Join(propertyDelimiter, compositeKeyProperties.Select(prop => instance.Property(prop))).ToSha256Long();
        }

        internal static ulong GetULongKeyHash(object instance, string propertyDelimiter, string[] compositeKeyProperties)
        {
            CheckArgs(instance, compositeKeyProperties);
            return string.Join(propertyDelimiter, compositeKeyProperties.Select(prop => instance.Property(prop))).ToSha256ULong();
        }
        
        private static void CheckArgs(object instance, string[] compositeKeyProperties)
        {
            Args.ThrowIfNull(instance);
            Args.ThrowIfNull(compositeKeyProperties);
            Args.ThrowIf(compositeKeyProperties.Length == 0, $"No CompositeKeyProperties specified for type ({instance.GetType().Name})");
        }
    }
}
