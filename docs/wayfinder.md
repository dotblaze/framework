# Wayfinder

- [Introduction](#introduction)
- [Complete Example: Link and Submit](#complete-example)
- [Generating the Functions](#generating-the-functions)
- [Using the Functions](#using-the-functions)
    - [Parameters](#parameters)
    - [Query Strings](#query-strings)
    - [Methods](#methods)
- [Defaults and Base URL](#defaults-and-base-url)
- [Naming](#naming)

<a name="introduction"></a>

## Introduction

Wayfinder writes a TypeScript function for each of your [routes](routing.md). A Vue or React frontend imports them instead of repeating addresses, and a wrong name or a missing parameter is an error when TypeScript compiles.

<a name="generating-the-functions"></a>

## Generating the Functions

```shell
dotblaze wayfinder:generate
```

This writes to `resources/js`:

| Path | Contents |
|---|---|
| `actions/{Namespace}/{Controller}.ts` | One function per action, for your application's controllers. |
| `routes/{name}/index.ts` | One function per [named route](routing.md#named-routes), packages included. `posts.show` is `show` in `routes/posts`. |
| `wayfinder.ts` | The code they share. |

| Option | Description |
|---|---|
| `--path` | Another folder, relative to the application. |
| `--skip-actions`, `--skip-routes` | Leave out one of the two. |

Run it again when your routes change, for example as part of `npm run build`:

```json
"scripts": {
    "routes": "dotblaze wayfinder:generate",
    "build": "npm run routes && vite build"
}
```

Unchanged files are not written again, and files for removed routes are deleted. The command recognizes its files by their first line and stops when one it needs to write is not its own. You can ignore the three paths in Git, if every build generates them.

<a name="using-the-functions"></a>

## Using the Functions

```ts
import { show, update } from './actions/Blog/Controllers/PostController';
import { index } from './routes/posts';

show(1);          // { url: '/posts/1', method: 'get' }
show.url(1);      // '/posts/1'
index.url();      // '/posts'
```

Inertia's `Link`, `router.visit`, and form `submit` accept the object with `url` and `method`.

<a name="parameters"></a>

### Parameters

A route with one parameter accepts the value itself. With any number, pass an object or an array:

```ts
show(1);
show({ post: 1 });
show([1]);
```

When the action takes a [model](routing.md#route-model-binding), an object with its key works too. The key is `id`, or the column chosen with `Bind`:

```ts
const post = { id: 1, title: 'Hello' };
show(post);
show({ post });
```

Values are encoded for the address. Optional parameters (`{page?}`, `{lang=en}`) may be left out, and a catch-all parameter (`{**path}`) keeps its slashes.

<a name="query-strings"></a>

### Query Strings

The last argument takes a `query` and a `fragment`. Arrays repeat the name, and `null` or `undefined` leaves it out:

```ts
index.url({ query: { page: 2, tag: ['a', 'b'] }, fragment: 'list' });   // '/posts?page=2&tag=a&tag=b#list'
show.url(1, { query: { preview: true } });
```

<a name="methods"></a>

### Methods

The function returns the route's first method. Every method the route accepts is also a property:

```ts
update(1).method;     // 'put'
update.patch(1);      // { url: '/posts/1', method: 'patch' }
update.definition;    // { methods: ['put', 'patch'], url: '/posts/{post}' }
```

<a name="defaults-and-base-url"></a>

## Defaults and Base URL

```ts
import { setBaseUrl, setUrlDefaults } from './wayfinder';

setUrlDefaults({ locale: 'en' });      // for a parameter that a call leaves out of its object
setBaseUrl('https://api.example.com'); // before every address
```

TypeScript still asks for a required parameter; the defaults are for objects built at run time and for optional parameters.

<a name="naming"></a>

## Naming

- Names become camel case: `two-factor.recovery-codes` is `recoveryCodes` in `routes/two-factor`.
- JavaScript keywords get a suffix: an action `Delete` becomes `deleteRoute`.
- An action with several addresses is an object with a function for each: `index['/archive']()`.
- Two names that become the same function stop the command with a message.

<a name="complete-example"></a>

## Complete Example: Link and Submit

In the [Blog application](examples.md#create-the-application), generate the functions and install TypeScript:

```shell
dotblaze wayfinder:generate
npm install --save-dev typescript
```

Create `resources/js/posts.ts`:

```ts
import { show, update } from './actions/Blog/Controllers/PostController';

const post = { id: 1, title: 'Hello' };

export const link = show.url(post, { query: { preview: true } });

export const save = () => fetch(update.url(post), {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify({ title: post.title }),
});
```

```shell
npx tsc --noEmit --strict --target es2022 --module esnext --moduleResolution bundler resources/js/posts.ts
```

Expected: no output, which means no errors. Change `show.url(post, ...)` to `show.url()` and TypeScript reports that an argument is missing. Bundle the file like your [other JavaScript](frontend.md#adding-other-javascript); esbuild and [Vite](vite.md) read TypeScript directly. The repository's `tests/Browser/wayfinder.js` compiles and runs the functions of the sample application.
