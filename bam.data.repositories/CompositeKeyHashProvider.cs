using System.Globalization;
using System.Reflection;
using System.Text;

namespace Bam.Data.Repositories
{
    internal static class CompositeKeyHashProvider
    {
        /// <summary>
        /// The marker a null key value encodes as. A non-null value always starts with its length, a digit, so the
        /// marker can't be mistaken for one.
        /// </summary>
        internal const char NullMarker = '~';

        public static ulong GetDeterministicId(object instance)
        {
            Args.ThrowIfNull(instance, "instance");
            string[] compositeKeyProperties = GetCompositeKeyProperties(instance.GetType());
            return GetULongKeyHash(instance, compositeKeyProperties);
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

        /// <summary>
        /// Gets the string the composite key hashes are taken over: each key value, in the order given, encoded
        /// so that distinct value tuples always give distinct strings (bam.data.repositories#22).
        /// </summary>
        /// <remarks>
        /// A null value is <see cref="NullMarker"/>. Any other value is its invariant-culture text prefixed by that
        /// text's length and a colon, <c>5:alpha</c>; an empty string is <c>0:</c>. Because each value says how long
        /// it is, no character inside a value can shift where the next one starts, so <c>("a\r\nb", "c")</c> and
        /// <c>("a", "b\r\nc")</c> differ, and <c>null</c> differs from <c>""</c>. Dates and times use the
        /// round-trip <c>O</c> format, so the key keeps their full precision and doesn't depend on the culture.
        /// </remarks>
        /// <param name="instance">The instance whose key values to encode.</param>
        /// <param name="compositeKeyProperties">The key property names, in key order.</param>
        /// <returns>The canonical hash input.</returns>
        public static string GetKeyHashInput(object instance, string[] compositeKeyProperties)
        {
            CheckArgs(instance, compositeKeyProperties);
            StringBuilder input = new StringBuilder();
            foreach (string property in compositeKeyProperties)
            {
                AppendKeyValue(input, instance.Property(property));
            }
            return input.ToString();
        }

        internal static void AppendKeyValue(StringBuilder input, object? value)
        {
            if (value is null)
            {
                input.Append(NullMarker);
                return;
            }

            string text = ToInvariantText(value);
            input.Append(text.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(text);
        }

        private static string ToInvariantText(object value)
        {
            switch (value)
            {
                case DateTime dateTime:
                    return dateTime.ToString("O", CultureInfo.InvariantCulture);
                case DateTimeOffset dateTimeOffset:
                    return dateTimeOffset.ToString("O", CultureInfo.InvariantCulture);
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString() ?? string.Empty;
            }
        }

        public static string GetStringKeyHash(object instance, HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            Args.ThrowIfNull(instance);
            return GetStringKeyHash(instance, GetCompositeKeyProperties(instance.GetType()), algorithm);
        }

        public static string GetStringKeyHash(object instance, Func<object, string[]> propertyNameSelector, HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            Args.ThrowIfNull(instance);
            return GetStringKeyHash(instance, propertyNameSelector(instance), algorithm);
        }

        public static string GetStringKeyHash(object instance, string[] compositeKeyProperties, HashAlgorithms algorithm)
        {
            return GetKeyHashInput(instance, compositeKeyProperties).HashHexString(algorithm);
        }

        public static string GetStringKeyHash(object instance, string[] properties, Func<object, string[], string> instanceStringifier, HashAlgorithms algorithm = HashAlgorithms.SHA256)
        {
            CheckArgs(instance, properties);
            return instanceStringifier(instance, properties).HashHexString(algorithm);
        }

        internal static int GetIntKeyHash(object instance, string[] compositeKeyProperties)
        {
            return GetKeyHashInput(instance, compositeKeyProperties).ToSha256Int();
        }

        internal static long GetLongKeyHash(object instance, string[] compositeKeyProperties)
        {
            return GetKeyHashInput(instance, compositeKeyProperties).ToSha256Long();
        }

        internal static ulong GetULongKeyHash(object instance, string[] compositeKeyProperties)
        {
            return GetKeyHashInput(instance, compositeKeyProperties).ToSha256ULong();
        }

        private static void CheckArgs(object instance, string[] compositeKeyProperties)
        {
            Args.ThrowIfNull(instance);
            Args.ThrowIfNull(compositeKeyProperties);
            Args.ThrowIf(compositeKeyProperties.Length == 0, $"No CompositeKeyProperties specified for type ({instance.GetType().Name})");
        }
    }
}
