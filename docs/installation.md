# Installation

- [Meet DotBlaze](#meet-dotblaze)
    - [Why DotBlaze?](#why-dotblaze)
- [Creating a DotBlaze Application](#creating-a-dotblaze-application)
    - [Requirements](#requirements)
    - [Building the Packages](#building-the-packages)
    - [Installing the Template](#installing-the-template)
    - [Creating the Application](#creating-the-application)
    - [Running the Application](#running-the-application)
- [Initial Configuration](#initial-configuration)
    - [Databases](#databases)
- [Updating DotBlaze](#updating-dotblaze)
- [Next Steps](#next-steps)

<a name="meet-dotblaze"></a>

## Meet DotBlaze

DotBlaze (a blaze: a fast, powerful flame) is a web framework that gives ASP.NET Core the developer experience of Laravel: a clear folder convention, facades, Eloquent-style models, hand-written migrations, queues, and a command line that runs through the application itself, like Artisan. Views are Razor (`.cshtml`) styled with Tailwind CSS, with Alpine.js for small interactions.

<a name="why-dotblaze"></a>

### Why DotBlaze?

DotBlaze does not replace ASP.NET Core. Routing, dependency injection, EF Core, Razor, cookie authentication, and Data Protection all do the real work; DotBlaze is a layer of conventions and Laravel-style APIs on top of them. You can use static facades (`Config.Get(...)`, `Log.Info(...)`) the Laravel way, or inject the same services through constructors the .NET way.

<a name="creating-a-dotblaze-application"></a>

## Creating a DotBlaze Application

<a name="requirements"></a>

### Requirements

- The [.NET 10 SDK](https://dotnet.microsoft.com/download).
- [Node.js](https://nodejs.org) and npm, to build the CSS and JavaScript (CI uses Node.js 22).
- A clone of the DotBlaze repository.

> [!NOTE]
> DotBlaze is used internally first, so its packages are **not published to nuget.org**. Until they are, you build them from the repository and install them from a local package folder, as shown below.

<a name="building-the-packages"></a>

### Building the Packages

Clone the repository and pack the core package into a local folder that will serve as your package source:

```shell
git clone git@github.com:mohali-id/dotblaze.git
cd dotblaze

dotnet pack src/DotBlaze -o ~/dotblaze-feed
```

If your application will use a database other than SQLite, the S3 disk, [Redis](redis.md), [Tinker](console.md#tinker), or the [testing helpers](testing.md), pack those packages too:

```shell
dotnet pack src/DotBlaze.Database.Postgres -o ~/dotblaze-feed
dotnet pack src/DotBlaze.Database.MySql -o ~/dotblaze-feed
dotnet pack src/DotBlaze.Database.SqlServer -o ~/dotblaze-feed
dotnet pack src/DotBlaze.Storage.S3 -o ~/dotblaze-feed
dotnet pack src/DotBlaze.Redis -o ~/dotblaze-feed
dotnet pack src/DotBlaze.Tinker -o ~/dotblaze-feed
dotnet pack src/DotBlaze.Testing -o ~/dotblaze-feed
```

Then register the folder as a NuGet source once:

```shell
dotnet nuget add source ~/dotblaze-feed --name dotblaze-local
```

<a name="installing-the-template"></a>

### Installing the Template and the CLI

Still in the repository root, install the application template and the `dotblaze` command line tool:

```shell
dotnet new install ./templates/dotblaze-app

dotnet pack src/DotBlaze.Cli -o ~/dotblaze-feed
dotnet tool install --global DotBlaze.Cli --add-source ~/dotblaze-feed
```

The tool is optional: everything it runs in your application also works with `dotnet run -- <command>`. See [Console Commands](console.md).

<a name="creating-the-application"></a>

### Creating the Application

Create a new application with `dotblaze new`, which runs `dotnet new dotblaze-app`. The name is used for the project, its root namespace, and the directory it is created in:

```shell
dotblaze new Blog
cd Blog
```

Without the CLI, run `dotnet new dotblaze-app -n Blog` instead.

The new application references the `DotBlaze` package (version `0.1.0`), which NuGet restores from the `dotblaze-local` source. See [Directory Structure](structure.md) for a tour of the generated files.

<a name="running-the-application"></a>

### Running the Application

Create the SQLite database by running the migrations, build the frontend assets, and start the application:

```shell
dotnet run -- migrate
npm install && npm run build
dotnet run
```

`dotnet run -- migrate` is DotBlaze's version of `php artisan migrate`: when the first argument is a command name, the application runs that command instead of starting the web server. See [Console Commands](console.md).

Once the server has started, open the URL it prints (by default `http://localhost:5000`). The welcome page shows the application name and a small Alpine.js counter, which confirms that both the CSS and the JavaScript were built.

To seed a test user (`test@example.com`, password `password`), run the seeder that ships with the template:

```shell
dotnet run -- db:seed
```

<a name="initial-configuration"></a>

## Initial Configuration

All configuration lives in the `config` directory, one JSON file per area. Values that differ per machine, such as passwords, belong in a `.env` file. Copy the example file to start:

```shell
cp .env.example .env
```

The template's `.env.example` lists `DB_PASSWORD` and the `AWS_*` variables (`AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, `AWS_BUCKET`, `AWS_ENDPOINT`) that the config files expect. The `.env` file is ignored by git. See [Configuration](configuration.md) for how config files, `.env`, and environment variables fit together.

<a name="databases"></a>

### Databases

A new application uses SQLite, with the database file at `database/app.db`. To use PostgreSQL, MySQL, or SQL Server, add the matching driver package, set `default` in `config/database.json`, and put the password in `.env`:

```shell
dotnet add package DotBlaze.Database.Postgres
```

```json
{
  "default": "pgsql",
  "connections": {
    "pgsql": { "driver": "pgsql", "host": "127.0.0.1", "port": "5432", "database": "dotblaze", "username": "postgres", "password": "${DB_PASSWORD}" }
  }
}
```

```ini
DB_PASSWORD=secret
```

Driver packages are loaded automatically by the driver name in the config, so no other code change is needed. See [Database: Getting Started](database.md) for details.

<a name="updating-dotblaze"></a>

## Updating DotBlaze

Pull the latest repository changes, pack again, and reinstall the template:

```shell
git pull
dotnet pack src/DotBlaze -o ~/dotblaze-feed
dotnet new install ./templates/dotblaze-app --force
```

> [!WARNING]
> All DotBlaze packages are currently version `0.1.0`. NuGet caches a package by its version, so after re-packing the same version your application keeps using the cached copy. Clear the cache with `dotnet nuget locals global-packages --clear` (or remove only the `dotblaze` folder from the global packages folder), then restore again.

<a name="next-steps"></a>

## Next Steps

Now that you have an application running, you may want to read:

- [Configuration](configuration.md)
- [Directory Structure](structure.md)
- [Frontend](frontend.md)
- [Request Lifecycle](lifecycle.md)
- [Routing](routing.md)
- [Database: Getting Started](database.md)
- [Deployment](deployment.md)
