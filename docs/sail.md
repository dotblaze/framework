# Sail

- [Introduction](#introduction)
- [Complete Example: PostgreSQL and Mail in Docker](#complete-example)
- [Installation](#installation)
- [Starting and Stopping](#starting-and-stopping)
- [Running Commands](#running-commands)
- [Services](#services)
    - [Databases](#databases)
    - [Redis](#redis)
    - [Mail](#mail)
    - [File Storage](#file-storage)
- [Ports](#ports)
- [Development Containers](#development-containers)
- [Customization](#customization)

<a name="introduction"></a>

## Introduction

Sail is a Docker environment for development: your application, its database, and other services run in containers. It is part of the [DotBlaze CLI](cli.md) and needs Docker with the Compose plugin. It is not for production; see [Deployment](deployment.md).

<a name="installation"></a>

## Installation

Run this in your application:

```shell
dotblaze sail:install --with=pgsql,redis,mailpit
```

It writes `compose.yaml` and `docker/Dockerfile`, both yours to change, and fills empty settings in `.env`. When a service needs a package your project does not have, the command tells you which one.

| Option | Description |
|---|---|
| `--with` | The [services](#services), separated by commas; `none` for only the application. Default: `pgsql,redis,mailpit`. |
| `--devcontainer` | Also write `.devcontainer/devcontainer.json`. |
| `--force` | Replace existing files. Use it to install again with other services. |

> [!NOTE]
> The container only sees your application's folder. A project reference to a folder outside it does not work without another volume in `compose.yaml`.

<a name="starting-and-stopping"></a>

## Starting and Stopping

```shell
dotblaze sail up        # Ctrl+C stops it
dotblaze sail up -d     # in the background
dotblaze sail logs -f app
dotblaze sail down      # add -v to delete the data too
```

The application is at `http://localhost:5000`. It runs with `dotnet watch`, so it builds and starts again when you change a file.

`bin`, `obj`, and the NuGet cache of the container are Docker volumes, so builds in the container and on your computer do not disturb each other. Files made in the container belong to your own user on Linux.

<a name="running-commands"></a>

## Running Commands

| Command | Runs |
|---|---|
| `dotblaze sail migrate` | An application command in the container. Every name Sail does not know itself works like this. |
| `dotblaze sail dotnet ...`, `npm ...`, `npx ...`, `node ...` | That tool in the container. |
| `dotblaze sail shell`, `dotblaze sail root-shell` | A shell, as your user or as root. |
| `dotblaze sail psql`, `mysql`, `redis` | The client of that service. |
| `dotblaze sail ps`, `logs`, `build`, `exec ...` | A Docker Compose command. |

Generators such as `dotblaze make:model` only write files, so run them without `sail`.

<a name="services"></a>

## Services

`compose.yaml` tells the application container where each service is, for example `DB_HOST: pgsql`. Your `.env` keeps `127.0.0.1`, so commands you run without Sail also reach the services.

<a name="databases"></a>

### Databases

Choose `pgsql` (PostgreSQL 17) or `mysql` (MySQL 8.4). `DB_CONNECTION` is set to it. The container creates the database and user from `DB_DATABASE`, `DB_USERNAME`, and `DB_PASSWORD` the first time it starts; later changes in `.env` need `dotblaze sail down -v`, which deletes the data. A new application uses SQLite and needs no service.

<a name="redis"></a>

### Redis

`redis` starts Redis 8. Set the [cache](cache.md), [queue](queues.md), or [session](session.md) driver to `redis` to use it.

<a name="mail"></a>

### Mail

`mailpit` catches all mail; read it at `http://localhost:8025`. `compose.yaml` sets `mail__default` to `smtp` for the container. Outside the container your `config/Mail.cs` decides.

<a name="file-storage"></a>

### File Storage

`rustfs` is an S3-compatible server for the `s3` [disk](filesystem.md). Create the bucket `local` in its console at `http://localhost:9001`, with `AWS_ACCESS_KEY_ID` and `AWS_SECRET_ACCESS_KEY` from `.env` to log in. It needs path-style addresses: `AWS_USE_PATH_STYLE_ENDPOINT=true` in `.env`, which `config/Filesystems.cs` reads in new applications.

<a name="ports"></a>

## Ports

Set these in `.env` when a port on your computer is taken:

| Variable | Default |
|---|---|
| `APP_PORT` | 5000 |
| `FORWARD_DB_PORT` | 5432 or 3306 |
| `FORWARD_REDIS_PORT` | 6379 |
| `FORWARD_MAILPIT_PORT`, `FORWARD_MAILPIT_DASHBOARD_PORT` | 1025, 8025 |
| `FORWARD_RUSTFS_PORT`, `FORWARD_RUSTFS_CONSOLE_PORT` | 9000, 9001 |

They only change the port on your computer. When you also run commands outside Docker, set `DB_PORT` to the same number as `FORWARD_DB_PORT`.

Variables of your shell win over `.env` in Docker Compose. An `AWS_SECRET_ACCESS_KEY` you exported for another project is used here too.

<a name="development-containers"></a>

## Development Containers

With `--devcontainer`, editors that support development containers can open the project inside the `app` container.

<a name="customization"></a>

## Customization

Change `compose.yaml` and `docker/Dockerfile` as you need, for example to install a system package, and run `dotblaze sail build`.

<a name="complete-example"></a>

## Complete Example: PostgreSQL and Mail in Docker

```shell
dotblaze new Shop
cd Shop
dotblaze sail:install --with=pgsql,mailpit
dotnet add package DotBlaze.Database.Postgres
dotblaze sail up -d
dotblaze sail migrate
dotblaze sail psql -c '\dt'
```

The last command lists the tables. Open `http://localhost:5000` for the application and `http://localhost:8025` for its mail. `dotblaze sail down -v` removes everything again.
