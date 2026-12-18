# SurveyX Toolkit native core

Phase 03 bootstrap: platform-neutral .NET 10 projects, separated from the WinUI preview and production Flutter application. No new production API calls or installers.

## Build and test

From this directory on Linux or Windows with the .NET 10 SDK:

```sh
dotnet restore SurveyX.Toolkit.Foundation.slnx --locked-mode
dotnet build SurveyX.Toolkit.Foundation.slnx -c Release --no-restore
dotnet run --project tests/SurveyX.Toolkit.Tests.Foundation -c Release --no-build
```

The xUnit v3 test project is executable. NuGet lockfiles are committed for all seven projects; CI restores in locked mode and opts out of .NET/Test Platform telemetry. To update dependencies deliberately, review and regenerate lockfiles before committing. Tests cover units, numerical overflow, CRS mismatch, cancellation, architecture, six legacy IDs, mocked catalog, safe diagnostics and settings isolation.

Engine.Core and Contracts are dependency-free BCL projects. The Composition project wires preview mock services using Microsoft DI; Presentation uses CommunityToolkit.Mvvm. Application provides bounded CPU job scheduling and the legacy CLI parser. Infrastructure provides the validated legacy website wire contract; fixtures run locally without live endpoints. Application references contracts and core; Presentation references application/contracts; Infrastructure implements inward interfaces. The preview adapters deliberately return unknown status and never invoke the production account/API, files, registry or processes.

This is a foundation, not a certified surveying engine. Projected CRS codes are caller assertions; there is no CRS validation, conversion, geodesic calculation, adjustment or real project persistence yet. See [Phase 03](../docs/winui-migration/PHASE_03_FOUNDATION.md).
