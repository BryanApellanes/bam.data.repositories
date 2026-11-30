using System.Reflection;

namespace Bam.Data.Repositories.Tests
{
    /// <summary>
    /// A <see cref="Repository"/> held in memory, for testing the base class's own logic (<c>Save</c>,
    /// <c>LoadByKey</c>, <see cref="KeyedAuditRepoData.SaveByKey{T}"/>) without a database. It stores copies, never the
    /// caller's instance, so a test sees what a real store would hand back. Queries support equality filters only
    /// (what <c>Query(dynamic)</c> and dictionary queries build); anything else throws <see cref="NotSupportedException"/>.
    /// </summary>
    internal sealed class MemoryRepository : Repository
    {
        private readonly Dictionary<Type, List<object>> _rows = new Dictionary<Type, List<object>>();
        private ulong _nextId;

        /// <summary>
        /// Gets how many rows of <typeparamref name="T"/> are stored.
        /// </summary>
        public int CountOf<T>() => Rows(typeof(T)).Count;

        public override T Create<T>(T toCreate) => (T)Create(typeof(T), toCreate);

        public override object Create(object toCreate) => Create(toCreate.GetType(), toCreate);

        public override object Create(Type type, object toCreate)
        {
            object stored = Copy(type, toCreate);
            ulong id = ++_nextId;
            stored.Property("Id", id, false);
            toCreate.Property("Id", id, false);
            if (stored is IRepoData repoData && string.IsNullOrEmpty(repoData.Uuid))
            {
                repoData.Uuid = Guid.NewGuid().ToString();
                ((IRepoData)toCreate).Uuid = repoData.Uuid;
            }

            Rows(type).Add(stored);
            return Copy(type, stored);
        }

        public override T Retrieve<T>(int id) => (T)Retrieve(typeof(T), (ulong)id);

        public override T Retrieve<T>(long id) => (T)Retrieve(typeof(T), (ulong)id);

        public override T Retrieve<T>(ulong id) => (T)Retrieve(typeof(T), id);

        public override T Retrieve<T>(string uuid) => (T)Retrieve(typeof(T), uuid);

        public override object Retrieve(Type objectType, long id) => Retrieve(objectType, (ulong)id);

        public override object Retrieve(Type objectType, ulong id) =>
            Rows(objectType).Where(row => ((IRepoData)row).Id == id).Select(row => Copy(objectType, row)).FirstOrDefault()!;

        public override object Retrieve(Type objectType, string uuid) =>
            Rows(objectType).Where(row => ((IRepoData)row).Uuid == uuid).Select(row => Copy(objectType, row)).FirstOrDefault()!;

        public override IEnumerable<T> RetrieveAll<T>() => RetrieveAll(typeof(T)).Cast<T>();

        public override IEnumerable<object> RetrieveAll(Type type) => Rows(type).Select(row => Copy(type, row)).ToList();

        public override void BatchRetrieveAll(Type dtoOrPocoType, int batchSize, Action<IEnumerable<object>> processor) =>
            processor(RetrieveAll(dtoOrPocoType));

        public override IEnumerable<object> Query(string propertyName, object propertyValue) => throw new NotSupportedException();

        public override IEnumerable<T> Query<T>(Func<T, bool> query) => RetrieveAll<T>().Where(query).ToList();

        public override IEnumerable<T> Query<T>(Dictionary<string, object> queryParameters) => Query(typeof(T), queryParameters).Cast<T>();

        public override IEnumerable<object> Query(Type type, Dictionary<string, object> queryParameters) =>
            Rows(type).Where(row => queryParameters.All(pair => Equals(Stored(row.Property(pair.Key)), Stored(pair.Value)))).Select(row => Copy(type, row)).ToList();

        public override IEnumerable<object> Query(Type type, Func<object, bool> predicate) => RetrieveAll(type).Where(predicate).ToList();

        public override IEnumerable<T> Query<T>(IQueryFilter query) => Query(typeof(T), query).Cast<T>();

        public override IEnumerable<object> Query(Type type, IQueryFilter query) =>
            Query(type, query.Parameters.ToDictionary(parameter => parameter.ColumnName, parameter => parameter.Value!));

        public override T Update<T>(T toUpdate) => (T)Update(typeof(T), toUpdate!);

        public override object Update(object toUpdate) => Update(toUpdate.GetType(), toUpdate);

        public override object Update(Type type, object toUpdate)
        {
            ulong id = ((IRepoData)toUpdate).Id;
            List<object> rows = Rows(type);
            int index = rows.FindIndex(row => ((IRepoData)row).Id == id);
            if (index < 0)
            {
                throw new InvalidOperationException($"No {type.Name} with id {id} to update.");
            }

            rows[index] = Copy(type, toUpdate);
            return Copy(type, rows[index]);
        }

        public override bool Delete<T>(T toDelete) => Delete(typeof(T), toDelete!);

        public override bool Delete(object toDelete) => Delete(toDelete.GetType(), toDelete);

        public override bool Delete(Type type, object toDelete) =>
            Rows(type).RemoveAll(row => ((IRepoData)row).Id == ((IRepoData)toDelete).Id) > 0;

        /// <summary>
        /// A value as a database would hold it: query filters map a <see cref="ulong"/> to a <see cref="long"/>
        /// (<c>Dao.MapUlongToLong</c>), and DAOs store it the same way, so both sides are compared mapped.
        /// </summary>
        private static object? Stored(object? value) => value is ulong unsigned ? unsigned.MapToLong() : value;

        private List<object> Rows(Type type)
        {
            if (!_rows.TryGetValue(type, out List<object>? rows))
            {
                rows = new List<object>();
                _rows.Add(type, rows);
            }

            return rows;
        }

        private static object Copy(Type type, object source)
        {
            object copy = Activator.CreateInstance(type)!;
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.CanRead && property.CanWrite && property.GetIndexParameters().Length == 0)
                {
                    property.SetValue(copy, property.GetValue(source));
                }
            }

            return copy;
        }
    }
}
