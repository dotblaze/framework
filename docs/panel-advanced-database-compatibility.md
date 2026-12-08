# Database compatibility

- [Configure a connection](#configure-a-connection)
- [Check the model and queries](#check-the-model-and-queries)

Panel uses the framework’s configured connection and EF model metadata for resource lookups, filters, pagination and writes. SQLite is used by the local SampleApp screenshot runner.

<a name="configure-a-connection"></a>

## Configure a connection

```dotenv
DB_CONNECTION=sqlite
DB_DATABASE=database/app.db
```

For PostgreSQL, MySQL or SQL Server, install the corresponding [database driver](database.md) and use the connection settings from that guide. Apply the application’s migrations before opening a resource.

<a name="check-the-model-and-queries"></a>

## Check the model and queries

Use a single scalar primary key. Search case sensitivity follows the provider and collation. If a form binds a JSON array to a typed list, configure a matching value converter. Relationship repeaters require the parent and children to share a connection. Test these behaviors against the database used in production.

```sh
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Panel
```

The command runs the Panel suite with its configured test fixtures. Passing SQLite tests alone does not establish compatibility with another provider.
