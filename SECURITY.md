# Security policy

## Reporting a vulnerability

Please do **not** open a public issue for a security problem.

Report it through GitHub's private vulnerability reporting: on this repository's **Security**
tab, choose **Report a vulnerability**. You can also write to admin@bitlakelab.com.

Include what you found, the package and its version, the runtime version
(`CavRuntime.RuntimeVersion`), the platform, and the steps to reproduce it. We will
acknowledge the report, keep you informed while we work on it, and credit you in the release
notes if you wish.

## Scope

- The package's C# code in this repository and its scripts.
- The prebuilt runtime libraries the package ships. Report problems in them here as well; the
  maintainers handle them with the runtime's developers.
- How the runtime checks what it downloads (the catalog's signature, models' digests).

## Supported versions

Security fixes go into the latest released version. While the package is below 1.0, there are no
backports to older versions.
