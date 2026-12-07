# Care Academy publishing on Windows Server with IIS

Publish the Angular frontend, API Gateway, and seven services to IIS on one Windows Server. Use one public HTTPS domain, such as `academy.example.com`; IIS forwards `/api` requests to the internal Gateway. PostgreSQL, MongoDB, and RabbitMQ run as Windows services on this server or on private infrastructure hosts.

This guide uses native IIS hosting. The existing `docker-compose.yml` remains a local development setup. Replace the example domain, paths, credentials, and infrastructure addresses with your server values.

## Run the application in local IIS

For this computer, [Publish-LocalIis.ps1](Publish-LocalIis.ps1) prepares a separate **LocalDevelopment** payload and [Install-LocalIis.ps1](Install-LocalIis.ps1) applies it with Windows administrator rights. This local setup uses HTTP and loopback bindings; follow the production sections below for a public HTTPS deployment.

| Local application | Canonical address | Compatibility address |
|---|---|---|
| Frontend | `http://localhost:8180` | — |
| Gateway | `http://localhost:8110` | `http://localhost:5000` |
| Identity through Exams | Ports `8111` through `8117`, in the service order listed below | Ports `5001` through `5007` |

The seven service ports are Identity 8111, Academic 8112, Students 8113, Attendance 8114, Devices 8115, Accounts 8116, and Exams 8117. Backend sites bind both IPv4 and IPv6 loopback. Compatibility aliases keep existing local callers, including the Angular development proxy on port 4300, connected after cutover.

Prepare a fresh payload without changing IIS or requesting elevation:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\Publish-LocalIis.ps1 -ReleasePath .\.artifacts\iis\verified-20261206-02 -PrepareOnly
```

The command prints its new `plan.json` path. To prepare and apply a fresh deployment in one run, omit `-PrepareOnly`; Windows prompts for administrator credentials when needed. To apply an already prepared plan, run the following from Administrator PowerShell, replacing the example path:

```powershell
.\deploy\Install-LocalIis.ps1 -PlanPath .\.artifacts\iis-local\deployments\YOUR_DEPLOYMENT_NAME\plan.json
```

The payload copies existing local database, broker, and JWT settings from the source configuration into the ignored `.artifacts/iis-local/releases/<name>` directory. It sets local service URLs, disables all demo seeders, and clears bootstrap credentials. Source files and the input release remain unchanged; existing business data is reused without a database reset.

Before applying, install the required IIS components manually or stage the verified Microsoft installer cache, including `installers.json`, under `.artifacts/iis-local/installers`. The administrator helper verifies cached installers before installing missing components; the wrapper does not download this cache automatically.

Deployment results and phase logs are written to `.artifacts/iis-local/deployments/<name>/result.json` and `deployment.log`. The installer validates ownership before stopping known native backends, attempts to restart them after a failed cutover, and adopts the existing `IdentityService` site only when its physical path belongs to this project's published artifacts. Unrelated IIS sites are retained.

## Deploy a copied release on another server

Use the portable [Deploy-CareAcademyServer.ps1](Deploy-CareAcademyServer.ps1) wrapper on the target server. Keep it beside [Prepare-ServerPrerequisites.ps1](Prepare-ServerPrerequisites.ps1) and [Install-ServerIis.ps1](Install-ServerIis.ps1). Unlike the local deployment plan, these scripts accept the copied release's actual server path.

For the prepared server `118.179.158.165`, the copied input is `D:\iis-local\releases\local-20261206-01`. Its PostgreSQL instance has the six empty application databases. Run this command **inside the remote server's Administrator PowerShell**:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File D:\CareAcademy-Setup-20261207-01\Deploy-CareAcademyServer.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01
```

The wrapper asks whether the databases are new or already restored, then requests the PostgreSQL password and administrator credentials through hidden console input. `NEW` requests Identity's first-administrator bootstrap; `RESTORED` uses an existing administrator for verification. It never restores, clears, or overwrites database records. To retain records from another computer, restore the complete database backups before selecting `RESTORED`.

The prerequisite helper downloads pinned vendor packages and verifies their SHA256 hashes or publisher signature. With the wrapper's explicit installation mode, it provisions a fresh MongoDB 7 installation and a fresh Erlang/RabbitMQ installation, authenticates both, and restricts their listeners to loopback. Existing infrastructure that is not owned by this setup requires separate review; the helper refuses to replace it. MongoDB 7 supports Windows Server 2019. [MongoDB Windows installation](https://www.mongodb.com/docs/v7.0/tutorial/install-mongodb-on-windows/), [RabbitMQ/Erlang compatibility](https://www.rabbitmq.com/docs/which-erlang).

The IIS helper stages a new release without changing the copied input. It uses separate `CareAcademy-Services-*` sites and pools, backend ports `5000` through `5007` on IPv4 loopback, and frontend port `8180`. It checks port ownership, backs up IIS, generates a fresh shared JWT signing key, disables demo seeding, and clears temporary administrator bootstrap settings after Identity starts. Other sites, including the existing `CareAcademy:8555` and applications on ports `443` and `8111`, keep their own paths and bindings.

By default, the frontend uses **`http://127.0.0.1:8180` inside the remote desktop session**. Public IP access requires an existing trusted certificate valid for the server IP, with a private key in `LocalMachine\My`. Once that certificate is installed, add these arguments to the wrapper command:

```powershell
-PublicIp 118.179.158.165 -FrontendPort 8180 -SslThumbprint YOUR_CERTIFICATE_THUMBPRINT
```

This selects `https://118.179.158.165:8180`. It does not reuse an expired certificate or bypass certificate validation. A domain-based deployment can use the earlier production release workflow and IIS binding instructions.

The wrapper checks startup for all nine applications, administrator sign-in, nine protected API endpoints, and the four required RabbitMQ consumers. Review `verification-result.json` in the newly staged release. The IIS helper also writes `deployment-result.json`, including the IIS backup name. Infrastructure settings and service credentials stay under the protected `C:\ProgramData\CareAcademy\prerequisites` directory; do not include that directory in source control or a distributable release ZIP.

Preview validation without prompts, installation, or IIS changes:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File D:\CareAcademy-Setup-20261207-01\Deploy-CareAcademyServer.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01 -WhatIf
```

If a prerequisite installation fails, keep its protected logs and owned data for inspection. The helper does not reset a partially installed database on a rerun. IIS deployment failures attempt to restore the previously owned site and pool settings; they never reset application databases.

## Prepare the runtime

The repository currently targets **.NET 9**. Its support ended on **November 10, 2026**. Upgrade the projects and compatible dependencies to a supported release, such as **.NET 10 LTS**, and validate the application before a public launch. Installing a newer runtime alone does not retarget the existing `net9.0` applications. [Microsoft support notice](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/)

On Windows Server, install:

1. IIS, Static Content, the Management Console, and **Application Initialization**.
2. The **ASP.NET Core Hosting Bundle matching the published target framework**. Install IIS first, or repair the Hosting Bundle after installing IIS.
3. IIS **URL Rewrite** and **Application Request Routing**, also called ARR. At the server level in IIS Manager, open Application Request Routing Cache, select Server Proxy Settings, and enable proxying.
4. A valid TLS certificate and DNS record for your public domain.
5. Supported PostgreSQL, MongoDB, and RabbitMQ installations, or reachable private managed equivalents. RabbitMQ on Windows also requires a compatible Erlang installation.

The build machine needs the matching .NET SDK, a Node.js version compatible with this Angular project, npm, and Chrome for the browser tests. Node.js and the .NET SDK are not required on the IIS server when you transfer completed publish artifacts. [IIS hosting](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/), [ARR proxy setup](https://learn.microsoft.com/en-us/iis/extensions/url-rewrite-module/reverse-proxy-with-url-rewrite-v2-and-application-request-routing), [RabbitMQ on Windows](https://www.rabbitmq.com/docs/install-windows)

## Create the IIS sites

Create these **nine IIS websites**, each with its own application pool. The folder column is relative to an example release directory such as `C:\inetpub\CareAcademy\releases\2026-12-06.1`.

| IIS website and application pool | Folder | Binding | Main assembly |
|---|---|---|---|
| CareAcademy-Web | `frontend` | Public domain on HTTPS 443; HTTP 80 redirects to HTTPS | Static Angular files |
| CareAcademy-Gateway | `gateway` | `127.0.0.1:5000` | `ApiGateway.dll` |
| CareAcademy-Identity | `identity` | `127.0.0.1:5001` | `Identity.Api.dll` |
| CareAcademy-Academic | `academic` | `127.0.0.1:5002` | `Academic.Api.dll` |
| CareAcademy-Students | `students` | `127.0.0.1:5003` | `Students.Api.dll` |
| CareAcademy-Attendance | `attendance` | `127.0.0.1:5004` | `Attendance.Api.dll` |
| CareAcademy-Devices | `devices` | `127.0.0.1:5005` | `Devices.Api.dll` |
| CareAcademy-Accounts | `accounts` | `127.0.0.1:5006` | `Accounts.Api.dll` |
| CareAcademy-Exams | `exams` | `127.0.0.1:5007` | `Exams.Api.dll` |

For the eight backend pools, set **.NET CLR Version = No Managed Code**, **Enable 32-Bit Applications = False**, **Start Mode = AlwaysRunning**, and **Idle Time-out = 0**. Set **Preload Enabled = True** on each backend application. Keep one ASP.NET Core application per pool; the published applications use in-process hosting. These settings keep background outbox dispatchers running between requests. Pool recycling still briefly stops the application's background work. [IIS application configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/advanced)

Enable Anonymous Authentication on the sites so requests reach ASP.NET Core; the APIs enforce JWT authentication and their own permissions. Under Anonymous Authentication, select **Edit**, then **Application pool identity**. Disable Windows and Basic Authentication for these sites. Give each `IIS AppPool\CareAcademy-...` identity Read and Execute access to its release folder. Grant write access only to a separate diagnostic folder if temporarily enabling startup logs. [IIS anonymous identity](https://learn.microsoft.com/en-us/iis/configuration/system.webserver/security/authentication/anonymousauthentication/)

Disable WebDAV modules and handlers for these applications so PUT and DELETE reach the APIs. Keep backend JSON error responses when configuring custom IIS error handling. [IIS WebDAV conflicts](https://learn.microsoft.com/en-us/troubleshoot/iis/http-error-405-website)

Use explicit loopback IP bindings for ports 5000-5007, with an empty host-name field. Expose the public frontend on 443 and, if used for redirection, 80. Keep database, RabbitMQ, management, and backend ports private. Configure IIS bindings for the backend ports; `launchSettings.json` is a development setting.

## Prepare the databases and broker

Create six PostgreSQL databases:

| Service | Database | Application login |
|---|---|---|
| Identity | `identity_db` | `care_identity` |
| Academic | `academic_db` | `care_academic` |
| Students | `students_db` | `care_students` |
| Attendance | `attendance_db` | `care_attendance` |
| Accounts | `accounts_db` | `care_accounts` |
| Exams | `exams_db` | `care_exams` |

For a new installation, a PostgreSQL administrator can run the following in `psql`. Set the password interactively with `\password`.

```sql
CREATE ROLE care_identity LOGIN;
\password care_identity
CREATE DATABASE identity_db OWNER care_identity;
CREATE ROLE care_academic LOGIN;
\password care_academic
CREATE DATABASE academic_db OWNER care_academic;
CREATE ROLE care_students LOGIN;
\password care_students
CREATE DATABASE students_db OWNER care_students;
CREATE ROLE care_attendance LOGIN;
\password care_attendance
CREATE DATABASE attendance_db OWNER care_attendance;
CREATE ROLE care_accounts LOGIN;
\password care_accounts
CREATE DATABASE accounts_db OWNER care_accounts;
CREATE ROLE care_exams LOGIN;
\password care_exams
CREATE DATABASE exams_db OWNER care_exams;
```

These statements are for new databases. For an existing installation, restore its backups and confirm ownership and permissions instead. The APIs currently create and extend their schema at startup, including audit functions and triggers, so the startup database account needs DDL permissions on its own databases. Run one instance of each service for the first schema initialization. Introduce controlled migrations before changing to a restricted runtime-only database account.

For MongoDB, configure authentication and create a user with `readWrite` access to **`devices_db`**. Devices uses that database for device registrations, raw punch records, and pending device audit events. URL-encode credentials embedded in a MongoDB connection URI.

In RabbitMQ, create a dedicated application user and a virtual host named **`care-academy`**. Grant that user configure, write, and read permissions on this virtual host. All seven services must use the same broker and virtual host. Preserve RabbitMQ's data directory across restarts and upgrades. [RabbitMQ virtual hosts](https://www.rabbitmq.com/docs/vhosts)

Configure the three infrastructure services to start automatically. **Redis is currently unused** and is not required for this deployment.

## Build the release

Run [Publish-Iis.ps1](Publish-Iis.ps1) in PowerShell from the repository root on the build machine. Replace the domain with your own:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\Publish-Iis.ps1 -Domain academy.example.com -InstallDependencies
```

The execution-policy option applies to this PowerShell process. The script runs backend and frontend tests, publishes all eight backend applications as framework-dependent Windows x64 applications, builds Angular for production, sets the frontend HTTPS domain, and creates a release ZIP. It does not change IIS, send files to a server, or copy databases.

`-InstallDependencies` runs `npm ci`. Use it on a clean build machine or when synchronizing installed dependencies with `package-lock.json`. You can omit it when the frontend dependencies are already installed. Each backend publish restores its required Windows runtime assets.

Preview without running tools or writing files:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\Publish-Iis.ps1 -Domain academy.example.com -WhatIf
```

To select a release name and output directory:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\Publish-Iis.ps1 -Domain academy.example.com -OutputRoot C:\Builds\CareAcademy -ReleaseName 2026-12-06.1
```

The default output is `.artifacts/iis/<Dhaka timestamp>-<unique suffix>`, with a sibling ZIP of the same name. Existing release, staging, and ZIP paths are never overwritten. A failed build retains its staging output for diagnosis and returns an error. Choose a new release name after a failure. `-SkipTests` explicitly skips both test suites and records that fact in the manifest; `-SkipArchive` produces the release directory without a ZIP.

| Release content | Purpose |
|---|---|
| `identity`, `academic`, `students`, `attendance`, `devices`, `accounts`, `exams`, `gateway` | Separate IIS backend application folders with generated `web.config` files |
| `frontend` | Angular browser files and the IIS HTTPS/API/route configuration for your domain |
| `docs/IIS-PUBLISHING.md` | These server setup instructions |
| `INSTALL.txt` | Release installation notes |
| `release.json` | Target frameworks, domain, test status, and SHA256 hashes of payload files, excluding the manifest itself |

The script removes published connection strings, the JWT signing key, bootstrap settings, and environment-specific `appsettings` files. Published RabbitMQ username/password values are empty until IIS supplies them. Configure the server values in the next section before starting the applications. Source settings remain unchanged.

Copy or extract the eight backend folders and the frontend folder to the new release directory on Windows Server, then point each IIS site's physical path at its corresponding folder. The script has already replaced the example domain in **`frontend/web.config`**.

## Configure server environment variables

Keep credentials in protected server configuration, outside the build artifacts and source control. On IIS 10 or later, open **server-level Configuration Editor**, select **`system.applicationHost/applicationPools`**, open the application-pool collection, select the relevant pool, and edit its **`environmentVariables`** collection. Add the name/value entries below and apply the change. IIS stores these settings in its server configuration. Restrict access to that configuration and its backups. [IIS pool environment variables](https://learn.microsoft.com/en-us/iis/configuration/system.applicationhost/applicationpools/add/environmentvariables/)

For **all eight backend pools**, use:

| Environment variable | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `DOTNET_ENVIRONMENT` | `Production` |
| `Jwt__Issuer` | `CoachingManagement` |
| `Jwt__Audience` | `CoachingManagement.Web` |
| `Jwt__SigningKey` | The same newly generated random secret on all eight apps; at least 32 bytes |
| `Jwt__AccessTokenLifetimeMinutes` | `60` |
| `ServiceUrls__Identity` | `http://127.0.0.1:5001/` |

For **the seven service pools**, also set:

| Environment variable | Example value |
|---|---|
| `RabbitMq__Host` | `127.0.0.1` |
| `RabbitMq__User` | `care_app` |
| `RabbitMq__Password` | The broker application user's password |
| `RabbitMq__VirtualHost` | `care-academy` |

For Identity, Academic, Students, Attendance, Accounts, and Exams, set **`ConnectionStrings__Default`** to that service's PostgreSQL connection string. For example, Identity uses:

```text
Host=127.0.0.1;Port=5432;Database=identity_db;Username=care_identity;Password=REPLACE_WITH_DATABASE_PASSWORD
```

Use the database and application login from the earlier table for each other PostgreSQL service. For Devices, set:

```text
ConnectionStrings__Mongo=mongodb://care_devices:URL_ENCODED_PASSWORD@127.0.0.1:27017/devices_db?authSource=devices_db
Mongo__Database=devices_db
```

Set these additional HTTP dependency addresses:

| Application pool | Additional variables |
|---|---|
| Identity | `ServiceUrls__Students=http://127.0.0.1:5003/`; `ServiceUrls__Accounts=http://127.0.0.1:5006/` |
| Accounts | `ServiceUrls__Students=http://127.0.0.1:5003/`; `ServiceUrls__Academic=http://127.0.0.1:5002/` |
| Exams | `ServiceUrls__Students=http://127.0.0.1:5003/`; `ServiceUrls__Academic=http://127.0.0.1:5002/` |

These overrides are necessary on IIS because the production defaults otherwise use Docker names such as `identity-api` and `academic-api`.

For the **Gateway** pool, override every YARP destination:

| Environment variable | Value |
|---|---|
| `ReverseProxy__Clusters__identity__Destinations__d1__Address` | `http://127.0.0.1:5001/` |
| `ReverseProxy__Clusters__academic__Destinations__d1__Address` | `http://127.0.0.1:5002/` |
| `ReverseProxy__Clusters__students__Destinations__d1__Address` | `http://127.0.0.1:5003/` |
| `ReverseProxy__Clusters__attendance__Destinations__d1__Address` | `http://127.0.0.1:5004/` |
| `ReverseProxy__Clusters__devices__Destinations__d1__Address` | `http://127.0.0.1:5005/` |
| `ReverseProxy__Clusters__accounts__Destinations__d1__Address` | `http://127.0.0.1:5006/` |
| `ReverseProxy__Clusters__exams__Destinations__d1__Address` | `http://127.0.0.1:5007/` |

Keep any Gateway `ServiceUrls__Academic`, `Students`, `Accounts`, or `Exams` overrides consistent with these addresses if you add them; global search prefers an explicit `ServiceUrls` address over its YARP destination.

For a **fresh Identity database**, temporarily set:

```text
BootstrapAdmin__Email=YOUR_ADMIN_EMAIL
BootstrapAdmin__FullName=YOUR_ADMIN_NAME
BootstrapAdmin__Password=A_UNIQUE_PASSWORD_BETWEEN_12_AND_128_CHARACTERS
```

The bootstrap creates an administrator only when none exists. Remove the bootstrap password from server configuration after the account is verified, then recycle Identity. Existing installations retain their administrator accounts.

## Connect the public frontend

The included [frontend configuration example](iis/frontend.web.config.example) provides these rules in order:

1. Redirect public HTTP requests to your HTTPS domain.
2. Forward `/api` and `/api/...` to `http://127.0.0.1:5000/`, preserving the complete API path and query string.
3. Forward `/health` to the Gateway's basic liveness endpoint.
4. Serve `index.html` for Angular routes such as `/attendance/history` and `/audit-logs`.

Copy this example only to the static frontend's `web.config`. Keep each backend's SDK-generated `web.config`, which starts its ASP.NET Core assembly. URL Rewrite and ARR must be installed and proxying enabled before the frontend proxy rules work. [Angular route fallback](https://angular.dev/tools/cli/deployment)

Serve the frontend and API from the **same HTTPS origin**. The frontend already calls relative `/api/...` URLs. Production refresh cookies are `Secure`, `HttpOnly`, `SameSite=Strict`, and scoped to `/api/auth`, so the public proxy must preserve that path and `Set-Cookie` responses. This layout does not require a browser CORS change. The Gateway currently allows `localhost:4200` for development; a separate public API origin would require additional CORS and cookie changes.

Keep `Authorization`, `Cookie`, and `Set-Cookie` headers intact through ARR. The current application has no explicit trusted forwarded-header setup; absolute `Location` headers from some creation endpoints can contain an internal address. The Angular application uses response bodies for these records. Before adding clients that follow absolute response links or features that depend on the original client IP, configure and test trusted proxy forwarding and the public host. [YARP header behavior](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/header-guidelines)

## Start and verify

Start infrastructure first, then warm the applications in this order:

1. PostgreSQL, MongoDB, and RabbitMQ.
2. Identity, waiting for its schema initialization to finish.
3. Attendance, so its student and device event consumers are ready.
4. Academic and Students.
5. Devices, Accounts, and Exams.
6. Gateway and the public frontend.

Confirm that Identity and Attendance have connected RabbitMQ consumers before allowing student or device writes, especially with a new broker virtual host. This establishes the event queues before producers start sending live activity.

After changing environment variables, recycle the corresponding pools. From the Windows Server itself, check the eight backend listeners:

```powershell
foreach ($port in 5000..5007) {
    $response = Invoke-WebRequest -Uri "http://127.0.0.1:$port/health" -UseBasicParsing -TimeoutSec 20
    [pscustomobject]@{ Port = $port; Status = $response.StatusCode }
}
```

Each should return 200. These endpoints establish liveness; they do not prove that every database, broker connection, or business workflow is ready. From a browser, verify:

1. `https://academy.example.com/login` loads and HTTP redirects to HTTPS.
2. Admin sign-in works. In browser developer tools, `/api/auth/login` returns a secure refresh cookie. From the signed-in page's developer console, run `fetch('/api/auth/refresh', { method: 'POST', credentials: 'same-origin' }).then(r => r.status)`: expect 200 and a rotated refresh cookie. Reload the page afterward so the normal client session flow resumes.
3. Student, academic, staff, finance, attendance, and exam lists load; global search returns permitted records.
4. A direct link to `/attendance/history` or `/audit-logs` still loads after a browser refresh.
5. A controlled change to a designated test record produces an audit entry, and an event supported by notifications reaches the intended inbox. RabbitMQ consumers must be connected; delivery is asynchronous.
6. A Student account sees its own records and cannot open management APIs.
7. Backend and infrastructure ports cannot be reached from outside the server's intended private network.

Verify new databases with designated test records before loading production data. Use the application workflow checks again after restoring an existing database set.

## Transfer data and maintain releases

Publishing binaries does **not** transfer local records. To retain existing data, schedule a maintenance window, pause application writes, back up all six PostgreSQL databases and MongoDB `devices_db`, and restore them on the server before starting the corresponding sites. This includes stored student photos, accounts, fees, and audit history. Retain compatible service versions and outbox tables together. Save RabbitMQ configuration and its data directory using the broker's documented backup procedure.

For every release, keep the previous artifact directory, back up the databases and server configuration, and transfer the new artifacts into a new release directory. Use a maintenance window to switch IIS physical paths and recycle the pools. Preserve the pool environment variables and recheck folder permissions. Repeat the verification steps before reopening the application to users.

For an application rollback, repoint the sites to the previous release only if its code and event contracts are compatible with the current schema and queued events. A database rollback requires its own restore plan and maintenance window; it can discard changes made after the backup. Never reset the databases or remove audit history to deploy a new build.

## Troubleshoot publishing problems

If the isolated prerequisite setup failed after installing MongoDB, Erlang, and RabbitMQ, preserve `C:\ProgramData\CareAcademy\prerequisites`, including its ownership marker, credentials, configuration, and database directories. Do not rerun installers or reset credentials. With both dedicated services stopped, inspect the recovery preflight in Administrator PowerShell:

```powershell
.\deploy\Repair-ServerPrerequisites.ps1 -ReleasePath D:\iis-local\releases\local-20261206-01 -WhatIf
```

The recovery helper requires the original failed installation on the same machine and release. It rejects unrelated services, occupied ports, unexpected configuration, and incompatible installed versions. Run the same command without `-WhatIf` to start the owned loopback helper and verify MongoDB and RabbitMQ using their saved credentials. After it reports `Ready`, rerun `Deploy-CareAcademyServer.ps1`. Choose `NEW` only if the application databases still need their first administrator; enter passwords directly in the server's hidden prompts.

| Symptom | Check |
|---|---|
| IIS 500.19 | Hosting Bundle, URL Rewrite/ARR installation, configuration section permissions, and XML syntax |
| IIS 500.30 or 500.31 | Matching Hosting Bundle, Windows Application Event Log, application startup errors, and database/schema permissions |
| `Unrecognized configuration path 'MACHINE/WEBROOT/APPHOST/...'` during IIS setup | Use the updated installer: it saves stopped sites and pools, reloads IIS configuration, then applies authentication settings |
| 502 on `/api` | Gateway site/pool, ARR proxy enabled, and loopback port 5000 |
| Gateway 502 for one module | That service's site/pool and YARP destination; replace Docker hostnames with the IIS addresses |
| Sign-in works but session refresh fails | Public HTTPS, refresh cookie presence, preserved `/api/auth` path, and one public origin |
| 401 across several modules | Identity availability, shared JWT settings, and current account/session state |
| Refreshing an Angular page gives 404 | Frontend route fallback and the correct `browser` output folder |
| PUT or DELETE returns an IIS 405 | WebDAV/module interception on the relevant backend site; ASP.NET Core must receive these verbs |
| Notifications or audits stop while the site is idle | Application Initialization installed, pool AlwaysRunning, idle timeout 0, preload enabled, and broker connectivity |
| Audit/notification delivery is delayed | Source outbox, Identity consumers, shared RabbitMQ virtual host, and application logs |

Swagger is currently enabled by the API code and is reachable on the server's internal API bindings. The public configuration proxies `/api` and `/health`; it does not publish the services' `/swagger` endpoints. Collect diagnostics in access-controlled logs and turn off temporary verbose startup logging after troubleshooting.
