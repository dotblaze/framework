# Precognition

- [Introduction](#introduction)
- [Complete Example: Live Registration Errors](#complete-example)
- [Preparing a Route](#preparing-a-route)
    - [Field Names](#field-names)
    - [Leaving Out Slow Rules](#leaving-out-slow-rules)
- [The Client](#the-client)
    - [Vue and React](#vue-and-react)
    - [Alpine](#alpine)
- [The Protocol](#the-protocol)

<a name="introduction"></a>

## Introduction

Precognition shows validation errors while a user fills in a form, with the rules of your [form request](validation.md#form-request-validation). The frontend does not repeat them. It asks the server: a precognitive request runs the route's middleware, authorization, and validation, but not the action. DotBlaze speaks the same protocol as Laravel, so Laravel's npm packages work unchanged.

For forms without your own JavaScript, use the live validation of [live components](live-features-validation.md) instead.

<a name="preparing-a-route"></a>

## Preparing a Route

Add the `precognitive` middleware to a route whose action takes a form request:

```csharp
Route.Post<UserController>("/users", c => c.Store).Middleware("precognitive");
```

Other middleware still runs, so anything that changes data must be in the action or check `Request.IsPrecognitive()`. Rate limits count precognitive requests too: choose a `throttle` that allows for them. Put `precognitive` before middleware that may refuse the request, such as `auth`, so that the client recognizes the refusal.

<a name="field-names"></a>

### Field Names

On these routes, JSON errors use the names of the JSON input: `Email` becomes `email`, and `Items[0].Title` becomes `items.0.title`. This holds for the real submission as well, so name your form's fields in camel case.

A value of the wrong type, such as an empty string for a number, is an error for that field: "The age field is not valid."

<a name="leaving-out-slow-rules"></a>

### Leaving Out Slow Rules

Every rule runs for each precognitive request, also when the client asks about one field. Skip the expensive ones, such as a [breached password check](validation.md#validating-passwords), until the real submission:

```csharp
public override void Rules(RuleSet<RegisterRequest> rules)
{
    var live = Facade.Resolve<IHttpContextAccessor>().HttpContext!.Request.IsPrecognitive();
    rules.Field(r => r.Email).NotEmpty().EmailAddress();
    var password = rules.Field(r => r.Password).NotEmpty().MinimumLength(12);
    if (!live) password.Uncompromised();
}
```

<a name="the-client"></a>

## The Client

<a name="vue-and-react"></a>

### Vue and React

```shell
npm install laravel-precognition-vue
```

Use `laravel-precognition-react` for React. `useForm` takes the method, the address, and the initial data:

```vue
<script setup>
import { useForm } from 'laravel-precognition-vue';

const form = useForm('post', '/users', { name: '', email: '' });
</script>

<template>
    <form @submit.prevent="form.submit()">
        <input v-model="form.email" @change="form.validate('email')" />
        <div v-if="form.invalid('email')">{{ form.errors.email }}</div>
        <button :disabled="form.processing">Create user</button>
    </form>
</template>
```

[Laravel's documentation](https://laravel.com/docs/precognition) describes the rest of the client. With [Inertia](inertia.md) 2.3 or later, use the `Form` component's own support for Precognition.

<a name="alpine"></a>

### Alpine

Install `laravel-precognition-alpine` and register it before Alpine starts. The [Live](live.md) script starts Alpine for you, so use the `alpine:init` event:

```js
import Precognition from 'laravel-precognition-alpine';

document.addEventListener('alpine:init', () => window.Alpine.plugin(Precognition));
```

```html
<form x-data="{ form: $form('post', '/users', { name: '', email: '' }) }" @submit.prevent="form.submit()">
    @csrf
    <input name="email" x-model="form.email" @change="form.validate('email')" />
    <template x-if="form.invalid('email')"><div x-text="form.errors.email"></div></template>
    <button :disabled="form.processing">Create user</button>
</form>
```

The clients send no [CSRF token](csrf.md). Browsers that send `Sec-Fetch-Site` pass the [origin check](csrf.md#origin-verification); for older ones, add the token to the `headers` of the client's configuration.

<a name="the-protocol"></a>

## The Protocol

| | Header or status |
|---|---|
| Request | `Precognition: true` |
| Request, optional | `Precognition-Validate-Only: name,items.*.title` limits the errors to these fields |
| Valid | `204`, `Precognition-Success: true` |
| Invalid | `422` with `message` and `errors` |
| Every precognitive response | `Precognition: true` |
| Every response of the route | `Vary: Precognition` |

`Precognition-Validate-Only` has no effect without `Precognition: true`: a real submission is always validated completely. In a test:

```csharp
(await app.Client().WithHeader("Precognition", "true").PostJson("/users", new { email = "wrong" })).AssertStatus(422);
```

<a name="complete-example"></a>

## Complete Example: Live Registration Errors

In the [Blog application](examples.md#create-the-application) with `dotblaze make:auth`, add the middleware to the registration route in `routes/auth.cs`:

```csharp
Route.Post<AuthController>("/register", c => c.Register).Middleware("precognitive");
```

Without any JavaScript package, you can try it from the browser's console on `/register`:

```js
const response = await fetch('/register', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', Precognition: 'true', 'Precognition-Validate-Only': 'email' },
    body: JSON.stringify({ name: 'Ada', email: 'not-an-address' }),
});
console.log(response.status, await response.json());
```

Expected: status `422` and an error for `email` only, although the password is missing too. With a free address the status is `204`, and no user is created. The form itself still works as before.
