// DotBlaze passkeys client: window.Passkeys. See docs/passkeys.md.
(() => {
    const decode = value => Uint8Array.from(atob(value.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
    const encode = buffer => btoa(String.fromCharCode(...new Uint8Array(buffer))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

    async function send(method, url, body) {
        const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value ?? document.querySelector('meta[name="csrf-token"]')?.content;
        const headers = { Accept: 'application/json' };
        if (body) headers['Content-Type'] = 'application/json';
        if (token) headers.RequestVerificationToken = token;
        const response = await fetch(url, { method, headers, credentials: 'same-origin', body: body && JSON.stringify(body) });
        // A redirect here leads to a page, not to JSON: the user is already logged in (guest) or must verify their email address.
        if (response.redirected) throw Object.assign(new Error('Reload the page and try again.'), { status: 409, errors: {}, redirect: response.url });
        const data = await response.json().catch(() => ({}));
        // error.status is 423 when the password must be confirmed first.
        if (!response.ok) throw Object.assign(new Error(data.message ?? 'The request failed.'), { status: response.status, errors: data.errors ?? {} });
        return data;
    }

    const descriptors = list => (list ?? []).map(c => ({ type: c.type, id: decode(c.id), ...(c.transports ? { transports: c.transports } : {}) }));

    async function get({ options, submit }, extra, request = {}) {
        const o = await send('GET', options);
        const credential = await navigator.credentials.get({
            ...request,
            publicKey: { challenge: decode(o.challenge), rpId: o.rpId, timeout: o.timeout, userVerification: o.userVerification, allowCredentials: descriptors(o.allowCredentials) },
        });
        const r = credential.response;
        return send('POST', submit, {
            ...extra,
            credential: {
                id: credential.id, rawId: encode(credential.rawId), type: credential.type, clientExtensionResults: {},
                response: {
                    authenticatorData: encode(r.authenticatorData), clientDataJSON: encode(r.clientDataJSON),
                    signature: encode(r.signature), userHandle: r.userHandle ? encode(r.userHandle) : null,
                },
            },
        });
    }

    window.Passkeys = {
        supported: () => !!window.PublicKeyCredential,

        // Log in; resolves to { redirect }. Pass autofill: true to offer passkeys in an input with autocomplete="username webauthn".
        async verify({ remember = false, autofill = false, signal, routes = {} } = {}) {
            return get({ options: '/passkeys/login/options', submit: '/passkeys/login', ...routes }, { remember },
                { ...(signal ? { signal } : {}), ...(autofill ? { mediation: 'conditional' } : {}) });
        },

        // Confirm the password; resolves to { redirect }.
        async confirm({ routes = {} } = {}) {
            return get({ options: '/passkeys/confirm/options', submit: '/passkeys/confirm', ...routes }, {});
        },

        // Add a passkey for the logged-in user; resolves to { status, id, name }.
        async register({ name, routes = {} }) {
            const urls = { options: '/user/passkeys/options', submit: '/user/passkeys', ...routes };
            const o = await send('GET', urls.options);
            const credential = await navigator.credentials.create({
                publicKey: {
                    rp: { id: o.rp.id, name: o.rp.name }, user: { ...o.user, id: decode(o.user.id) }, challenge: decode(o.challenge),
                    pubKeyCredParams: o.pubKeyCredParams, timeout: o.timeout, attestation: o.attestation,
                    authenticatorSelection: { residentKey: 'required', requireResidentKey: true, userVerification: 'required' },
                    excludeCredentials: descriptors(o.excludeCredentials),
                },
            });
            const r = credential.response;
            return send('POST', urls.submit, {
                name,
                credential: {
                    id: credential.id, rawId: encode(credential.rawId), type: credential.type, clientExtensionResults: {},
                    response: { attestationObject: encode(r.attestationObject), clientDataJSON: encode(r.clientDataJSON), transports: r.getTransports?.() ?? [] },
                },
            });
        },
    };
})();
