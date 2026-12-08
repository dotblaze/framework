# Release Tokens

**DotBlaze has no Livewire-style configurable release-token API.** Do not invent a release configuration flag or assume signed snapshots are automatically expired by an application deployment.

- [Versioned runtime assets](#versioned-runtime-assets)
- [Deployment checklist](#deployment-checklist)
- [Build the client](#build-the-client)

<a name="versioned-runtime-assets"></a>

## Versioned runtime assets

```html
<head>
    {{ Live.Scripts() }}
</head>
```

The helper emits a versioned runtime URL. Live navigation compares the destination’s runtime URL with the loaded scripts; when it is absent or incompatible, it falls back to a normal page navigation. Use the helper rather than a manually pinned script URL. This check covers navigation compatibility, not a general server-side release token for each action.

<a name="deployment-checklist"></a>

## Deployment checklist

Build and deploy the server and generated Live assets together. Keep compatible state/action contracts during rolling deployments, or require clients to reload after an incompatible change. Share Data Protection keys between instances so one node can verify another node’s snapshots. Do not rotate or delete keys just to force a refresh: that can invalidate authentication and other protected data as well.

<a name="build-the-client"></a>

## Build the client

```sh
npm --prefix src/DotBlaze/Live ci
npm --prefix src/DotBlaze/Live run build
```

These commands are for framework contributors, not a requirement to consume the NuGet package. Commit generated `Assets/` files with the source change. See [deployment](deployment.md) and [installation](live.md#installation).

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
