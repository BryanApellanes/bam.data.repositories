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
        /// <c>("a", "b\r\nc")</c> differ, and <c>null</c> differs from <c>""</c>. These equal values key
        /// alike: a <see cref="DateTime"/> is its ticks, whatever its <see cref="DateTime.Kind"/>; a
        /// <see cref="DateTimeOffset"/> is its UTC ticks; a decimal drops trailing zeros. Other equal values may not (a
        /// <c>double</c> 0.0 and -0.0 render differently). Text with ill-formed UTF-16,
        /// and values with no text form (a type that doesn't override <c>ToString</c>), are refused, so distinct
        /// tuples give distinct hashed bytes, not only distinct strings. Because a date keys on its ticks, it must read
        /// back from the store at the precision it was keyed with: truncate date key values to the store's precision
        /// (microseconds for PostgreSQL <c>timestamp</c>, about 3 ms for SQL Server <c>datetime</c>) before saving them,
        /// or the stored key won't match the one recomputed from the stored value.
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
                AppendKeyValue(input, property, instance.Property(property));
            }
            return input.ToString();
        }

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        internal static void AppendKeyValue(StringBuilder input, string property, object? value)
        {
            if (value is null)
            {
                input.Append(NullMarker);
                return;
            }

            string text = ToInvariantText(property, value);
            try
            {
                // The hash is taken over UTF-8 bytes, where ill-formed UTF-16 (a lone surrogate) would become U+FFFD,
                // so two different lone surrogates would hash alike. Refuse it rather than let two values share a key.
                StrictUtf8.GetByteCount(text);
            }
            catch (EncoderFallbackException ex)
            {
                throw new ArgumentException($"The composite key property {property} holds ill-formed UTF-16 (a lone surrogate), which can't be keyed unambiguously.", property, ex);
            }
            input.Append(text.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(text);
        }

        private static string ToInvariantText(string property, object value)
        {
            switch (value)
            {
                case string text:
                    return text;
                case DateTime dateTime:
                    // Ticks alone, like DateTime.Equals: the Kind doesn't survive a database round trip, so it can't
                    // be part of the key.
                    return dateTime.Ticks.ToString(CultureInfo.InvariantCulture);
                case DateTimeOffset dateTimeOffset:
                    // The instant, like DateTimeOffset.Equals: the same moment keys alike whatever its offset.
                    return dateTimeOffset.UtcTicks.ToString(CultureInfo.InvariantCulture);
                case decimal number:
                    // Without trailing zeros, like decimal.Equals: 1.5m and 1.50m key alike.
                    return (number / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    string rendered = value.ToString() ?? string.Empty;
                    if (rendered == value.GetType().ToString())
                    {
                        // ToString isn't overridden, so every value of this type would render alike and share a key.
                        throw new NotSupportedException($"The composite key property {property} is a {value.GetType().Name}, which has no text form to key on; key on a string, number, date or other formattable value.");
                    }
                    return rendered;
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
