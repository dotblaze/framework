import { build } from 'esbuild';
for (const client of ['vue', 'react', 'inertia-vue', 'inertia-react']) {
    await build({
        entryPoints: [client + '.js'], loader: { '.css': 'text' }, bundle: true, minify: true, format: 'esm',
        define: { 'process.env.NODE_ENV': '"production"', __VUE_OPTIONS_API__: 'false',
            __VUE_PROD_DEVTOOLS__: 'false', __VUE_PROD_HYDRATION_MISMATCH_DETAILS__: 'false' },
        outfile: '../SampleApp/wwwroot/build/' + client + '.js'
    });
}
