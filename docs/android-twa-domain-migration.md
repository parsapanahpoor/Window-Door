# Android Trusted Web Activity domain migration

The archived signed Android APK (package `ir.panjerehyab.twa`, version 1.0.0.0, 895423 bytes, SHA-256 `48D300DDFC4DBDC7F0A0027B20A244FB4B1A91F7B58E9EB9273C904446F0F2BA`) contains launch URL `https://panjerehyab.ir/?utm_source=homescreen`. Cafe Bazaar's listing shows the same version and rounded size; the actual published APK has not been downloaded and byte-compared.

## Website
- Public, anonymous GET `/.well-known/assetlinks.json` serves the package name and public SHA-256 certificate fingerprint extracted from the archived APK.
- The absolute URL is `https://panjerehyab.com/.well-known/assetlinks.json`; after deployment verify direct HTTP 200, application/json, valid TLS, no redirect, exact package and certificate fingerprint.
- The existing PWA manifest is `https://panjerehyab.com/Site/Manifest/manifest.json`; its start URL is relative. No database migration or business logic change.
- SellerDashboardChecks includes an anonymous direct HTTP regression check against the MVC route.

## Android wrapper
- Preserve package ID `ir.panjerehyab.twa` and the existing signing identity; the `ir.` package-name prefix is not a DNS navigation origin.
- Correct the host, web manifest URL, full scope URL and the web origin in the Android asset statement to `panjerehyab.com`. Launch path remains `/?utm_source=homescreen`.
- Increment versionCode beyond the actual latest Bazaar release, and retain versionName convention.
- Build signed release locally. Verify full APK signature, signing certificate equality with the old APK and the actual market signing certificate, package ID/version, compiled host and default launch URL. Do not copy the signing key/passwords to Git or any third party.
- Test an upgrade from the archived version and a clean install in an Android emulator with Chrome and HTTPS website. Confirm correct initial origin, no unexpected custom-tab toolbar, browser navigation and basic anonymous flow; do not make real orders or send SMS.
- Only publish to the existing Bazaar listing after all release checks and owner authorization. Website deployment, Android signing, emulator test and Bazaar acceptance are separate gates.
