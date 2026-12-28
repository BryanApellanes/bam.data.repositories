# bam.data.repositories

## Projects

| Project | What it is |
|---|---|
| [`bam.data.repositories`](bam.data.repositories/README.md) | The repository pattern: `DaoRepository`, DAO generation, schema management and POCO-to-database mapping. |
| [`bam.data.repositories.mongo`](bam.data.repositories.mongo/README.md) | `MongoRepository`, a `Repository` backed by MongoDB. Its own project so MongoDB.Driver stays out of everything that references `bam.data.repositories` (bamtk#587). |
| `bam.data.repositories.tests` | Unit and integration tests for `bam.data.repositories`. |
| `bam.data.repositories.mongo.tests` | MongoDB integration tests; start a server with `start-test-containers.sh` (podman) and run with `--it`. |
