# MingXin.GitDesk

## About this solution

This is a layered startup solution based on [Domain Driven Design (DDD)](https://abp.io/docs/latest/framework/architecture/domain-driven-design) practises. All the fundamental ABP modules are already installed. Check the [Application Startup Template](https://abp.io/docs/latest/solution-templates/layered-web-application) documentation for more info.

### Pre-requirements

* [.NET10.0+ SDK](https://dotnet.microsoft.com/download/dotnet)
* [Node v18 or 20](https://nodejs.org/en)

### Configurations

The solution comes with a default configuration that works out of the box. However, you may consider to change the following configuration before running your solution:

* Check the `ConnectionStrings` in `appsettings.json` files under the `src/abp/MingXin.GitDesk.Web` and `src/abp/MingXin.GitDesk.DbMigrator` projects and change it if you need.

### Before running the application

* Run `abp install-libs` command on your solution folder to install client-side package dependencies. This step is automatically done when you create a new solution, if you didn't especially disabled it. However, you should run it yourself if you have first cloned this solution from your source control, or added a new client-side package dependency to your solution.
* Run `MingXin.GitDesk.DbMigrator` to create the initial database. This step is also automatically done when you create a new solution, if you didn't especially disabled it. This should be done in the first run. It is also needed if a new database migration is added to the solution later.

#### Generating a Signing Certificate

In the production environment, you need to use a production signing certificate. ABP Framework sets up signing and encryption certificates in your application and expects an `openiddict.pfx` file in your application.

To generate a signing certificate, you can use the following command:

```bash
dotnet dev-certs https -v -ep openiddict.pfx -p d460484d-bcb0-4204-ae04-196ad711947b
```

> `d460484d-bcb0-4204-ae04-196ad711947b` is the password of the certificate, you can change it to any password you want.

It is recommended to use **two** RSA certificates, distinct from the certificate(s) used for HTTPS: one for encryption, one for signing.

For more information, please refer to: [OpenIddict Certificate Configuration](https://documentation.openiddict.com/configuration/encryption-and-signing-credentials.html#registering-a-certificate-recommended-for-production-ready-scenarios)

> Also, see the [Configuring OpenIddict](https://abp.io/docs/latest/Deployment/Configuring-OpenIddict#production-environment) documentation for more information.

### Solution structure

This repository separates the service face from the desktop product modules:

* `src/abp/`: the ABP service-face projects. The strict five layers are `Domain`, `Application`, `Application.Contracts`, `EntityFrameworkCore`, `HttpApi`; `Domain.Shared`, `HttpApi.Client`, `Web`, `DbMigrator` are official companion projects.
* `src/abp/Modules/`: service-face business modules. `Identity`, `Workspace`, `Policy`, `Audit`, `Registry`, `License` each own six projects: `Domain`, `Domain.Shared`, `Application.Contracts`, `Application`, `EntityFrameworkCore`, `HttpApi`. Modules must not reference each other's implementation; cross-module interaction goes through contracts or domain events. Each module has its own placeholder `DbContext`; migrations will be added per module when the first aggregate root exists.
* `src/modules/`: desktop product modules, currently `GitExtension`, `Desk`, `Docker`, `AI`, `ScreenRecording`. Desktop modules must not reference `src/abp` domain or EF Core projects and must call the service face through RESTful APIs and OpenAPI contracts.
* `test/`: solution test projects.
* `etc/`: ABP scripts, run profiles and solution metadata.

The main applications are:

* `src/abp/MingXin.GitDesk.DbMigrator`: A console application which applies the migrations and also seeds the initial data. It is useful on development as well as on production environment.
* `src/abp/MingXin.GitDesk.Web`: ASP.NET Core MVC / Razor Pages application that is the essential web application of the solution.

#### Test Projects

The `test` folder contains the following test projects:

* `MingXin.GitDesk.Application.Tests`: Application layer tests.
* `MingXin.GitDesk.Domain.Tests`: Domain layer tests.
* `MingXin.GitDesk.EntityFrameworkCore.Tests`: Entity Framework Core integration tests.

### Current progress

* `docs/G0-脚手架落地记录.md`: scaffold, module split, build and startup baseline.
* `docs/G1-Workspace-纵向切片记录.md`: first vertical slice — `Workspace` team workspace CRUD, EF Core migration and REST endpoints (`api/workspaces`).
* [Workspace 功能设计与 Avalonia 界面基线](../GitDesk-Workspace功能设计与Avalonia界面基线-v1.0.html): design-first spec for Workspace journeys, states, Avalonia shell and token baseline.

## Deploying the application

Deploying an ABP application follows the same process as deploying any .NET or ASP.NET Core application. However, there are important considerations to keep in mind. For detailed guidance, refer to ABP's [deployment documentation](https://abp.io/docs/latest/Deployment/Index).

### Additional resources

You can see the following resources to learn more about your solution and the ABP Framework:

* [Web Application Development Tutorial](https://abp.io/docs/latest/tutorials/book-store/part-1)
* [Application Startup Template](https://abp.io/docs/latest/startup-templates/application/index)
