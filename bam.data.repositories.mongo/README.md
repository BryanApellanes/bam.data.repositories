# bam.data.repositories.mongo

A `Repository` backed by MongoDB: `MongoRepository`, and `MongoUnsignedLongConvention`, which stores `ulong` members as Decimal128 so the whole range up to `ulong.MaxValue` fits.

## Why it is a separate project

These types used to live in `bam.data.repositories`. They are the only reason that project referenced MongoDB.Driver, and MongoDB.Driver brings in SharpCompress, Snappier, ZstdSharp.Port and DnsClient for wire compression and DNS seed lists. Everything that references `bam.data.repositories`, the `bam` tool among them, shipped those packages too. Keeping MongoDB in its own project means only code that wants a MongoDB repository takes on MongoDB.Driver (bamtk#587).

The types keep the `Bam.Data.Repositories` namespace, so their full type names are unchanged and code that names them only needs a reference to this project. The assembly is now `bam.data.repositories.mongo`, though: an assembly-qualified name such as `Bam.Data.Repositories.MongoRepository, bam.data.repositories` no longer resolves.

## Key Classes

| Class | Description |
|---|---|
| `MongoRepository` | A `Repository` and `IQueryFilterable` backed by MongoDB. Each type is stored in a collection named after its full type name and matched by its key property (`[Key]`, else `Id`). Create, Retrieve (by id or uuid), Update, Delete, the typed filter-definition, `BsonDocument` and JSON Query overloads, and `Query<T>(dynamic)` work. `RetrieveAll`, `BatchRetrieveAll`, the predicate, dictionary and `IQueryFilter` Query overloads, the untyped `Query(dynamic)` and `Query(string propertyName, object value)` still throw `NotImplementedException`. |
| `MongoUnsignedLongConvention` | Convention pack that stores `ulong` and `ulong?` members as Decimal128. `MongoRepository` registers it, once per process, before it maps a type. |

See the XML documentation on `MongoRepository` for key handling, the unique index it creates, and how failures are reported.

## Dependencies

- bam.data.repositories (project reference)
- MongoDB.Driver 3.13.0 (package)
- net10.0

## Usage

```csharp
MongoRepository repo = new MongoRepository("mongodb://localhost:27017", "myDatabase");
Widget created = repo.Create(new Widget { Id = 7, Uuid = "uuid-7", Name = "Widget" });
Widget found = repo.Retrieve<Widget>(7UL);
```

MongoDB does not assign numeric keys, so set the key before `Create`.

## Tests

The integration tests are in `bam.data.repositories.mongo.tests` and run against a real MongoDB server. Start one with `start-test-containers.sh` at the repository root (podman, container `bam-data-test-mongo`, port 27017), then run the tests project with `--it`.
