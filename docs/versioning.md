# Release versions

The first development release is `0.1.0`. Windows displays it as `0.1.0.0`.
Use `major.minor.patch` for releases and keep the fourth Windows component at zero.

| Change | Next version from 0.1.0 |
| --- | --- |
| Fixes only | 0.1.1 |
| New features or breaking changes during development | 0.2.0 |
| First stable release with a documented compatibility policy | 1.0.0 |

After 1.0, increment major for incompatible changes, minor for compatible
features and patch for fixes. Reset lower components to zero on each bump.
Document migration steps for changes to saved projects.

## Release checklist

1. Set `Version` in `KnxHelden.SHES.App.csproj`. Set the same version with
   a trailing `.0` in `Package.appxmanifest` and `app.manifest` in the app folder.
2. Build the Windows package and run the test suite. Verify the version in
   Settings on a clean installation and test an upgrade from the previous release.
3. Tag the tested commit as `v0.1.0` for the first release. Use a new version
   for each subsequent published package.

The previous development manifest used `1.0.0.0`. Windows treats `0.1.0.0`
as a downgrade for that package identity. Use a separate test environment
and back up local projects before removing an older development installation.
