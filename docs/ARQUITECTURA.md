# OrderFlow — Arquitectura y plan de trabajo

Documento de referencia del proyecto. Lo leen los agentes al empezar cada fase y lo actualiza docs-keeper cuando una
decisión cambia. Versión 8 · 2026-11-21 (propuesta: ritmo nuevo y dependencias con ConsultPro).

---

## 1. Punto de partida: lo que ya resuelve el proyecto *Shop*

Shop es la plantilla de calidad. Todo lo de esta tabla se **conserva** en OrderFlow, con la misma intención (y los
mismos comentarios de "por qué").

| Área | Concepto en Shop | Dónde |
| --- | --- | --- |
| Capas | Models / Repository / Service / Host, cada capa registra lo suyo con un `AddXxx()` | `DependencyInjection.cs` por proyecto |
| Fronteras | `DisableTransitiveProjectReferences`: el host no puede ver el repositorio | `Shop.csproj` |
| Contratos | DTO (`record`) distinto de la entidad; el mapeo ocurre en el servicio | `EmployeeDto`, `ShopService` |
| Validación de entrada | `[BindRequired]`, `[EnumDataType]`, `[Range]`; enum sin valor 0 a propósito | `ShopController`, `EmployeeType` |
| Paginación | límites de `page` y `pageSize`, filtro y paginación traducidos a SQL, `AsNoTracking` | `ShopRepository` |
| Cancelación | `CancellationToken` de punta a punta; timeout por request → 504 | `Program.cs`, `GlobalExceptionHandler` |
| Errores | `IExceptionHandler` único + ProblemDetails (RFC 9457) con `traceId`; sin try/catch en capas | `GlobalExceptionHandler` |
| Logging | middleware de request: método, ruta, status, duración, traceId; sin query string; nivel según status | `RequestLoggingMiddleware` |
| Autenticación | JWT Bearer (`dotnet user-jwts` en dev, Authority/Audience por configuración) | `Program.cs` |
| Autorización | **fallback policy**: todo protegido por defecto; políticas por rol | `Program.cs` |
| Abuso | rate limiting por usuario (ventana fija) | `Program.cs` |
| Navegador | CORS restrictivo por configuración, solo los verbos y headers necesarios | `Program.cs` |
| Transporte | HTTPS redirect + HSTS fuera de dev | `Program.cs` |
| Salud | `/health` anónimo; el check de la base lo registra la capa dueña de la base | `AddShopRepository` |
| Observabilidad | OpenTelemetry: traces, métricas, logs; exportador OTLP opcional por configuración | `Program.cs` |
| Contrato | OpenAPI nativo + Swagger UI solo en dev, esquema Bearer documentado; enums como texto | `BearerSecuritySchemeTransformer` |
| Arranque seguro | fuera de Development falla si falta la cadena de conexión (fail fast) | `Program.cs` |
| Pruebas manuales | `.http` con casos felices **y** negativos (400, 401, 403, 429, CORS) | `Shop.http` |

Observaciones sobre Shop (no se copian tal cual):
- `EnsureCreated()` + `HasData` no conviven con migraciones: en OrderFlow todo es **Code First con migraciones**.
- `ConfigureAwait(false)` no aporta nada en ASP.NET Core; se puede omitir.
- La respuesta paginada es una lista sin metadatos: en OrderFlow se usa un sobre de paginación.
- No hay pruebas automatizadas ni endpoints de escritura: son los huecos más grandes.
- Un solo `/health`: en OrderFlow se separan liveness, readiness y startup.

## 2. Conceptos que faltan para una API robusta (y en qué fase entran)

| # | Concepto | Por qué importa en OrderFlow | Fase |
| --- | --- | --- | --- |
| 1 | Migraciones Code First, dos contextos (catálogo y tenant) | alta de tenants y evolución del esquema por código | F1–F2 |
| 2 | Multi-tenancy: resolución del tenant, enrutamiento de conexión, `SESSION_CONTEXT`, filtros globales | aislamiento de datos, base compartida + dedicadas (en dos pasos) | F3 (compartida), F4 (dedicadas) |
| 3 | Aprovisionamiento y migración de tenants por endpoint | nadie vuelve a ejecutar SQL a mano | F4 |
| 37 | Base de datos en **Azure SQL desde F1** (ADR 15): servidor solo Entra, free tier, firewall, reintentos, SKU explícito para dedicadas | experiencia real de nube desde el inicio, con costo controlado | F1, F4 |
| 4 | Versionado de API (`/api/v1`) y headers de deprecación (`Sunset`) | cambiar contratos sin romper clientes | F0 |
| 5 | Options pattern con validación al arrancar (`ValidateOnStart`) | configuración errónea = la app no arranca | F0 |
| 6 | Fundamentos de código: `Directory.Build.props`, `Directory.Packages.props`, analizadores, `.editorconfig`, advertencias como errores | calidad uniforme desde el día uno; después cuesta mucho meterlo | F0 |
| 7 | Health checks separados: liveness, readiness, startup | el orquestador sabe si reiniciar o solo sacar de rotación | F0, F9 |
| 8 | Tiempo y dinero: `DateTimeOffset` UTC, `TimeProvider` inyectado, `decimal` con redondeo explícito | vencimientos probables en pruebas, montos exactos | F2 |
| 9 | Request/Response DTOs por operación + FluentValidation | escrituras seguras, mensajes 400/422 consistentes | F6 |
| 10 | Errores de dominio → ProblemDetails tipados (404, 409, 412, 422) con catálogo de `type` documentado | el cliente distingue "no existe" de "conflicto" | F6 |
| 11 | Autorización a nivel de recurso (permisos, no solo roles) — OWASP API #1 (BOLA) | dentro del tenant, no todos pueden todo | F3, F6 |
| 12 | Concurrencia optimista (`rowversion` → `ETag` / `If-Match` → 412) | dos usuarios editando la misma orden | F6 |
| 13 | Idempotencia en POST (`Idempotency-Key`) | reintentos de red no duplican órdenes | F6 |
| 14 | Transacciones y reglas de negocio en el **dominio** (máquina de estados, total de la orden, ledger de inventario) | una regla vive en un solo lugar y se prueba sin base de datos | F2 (modelo), F6 |
| 15 | Paginación con sobre, filtros y orden por lista blanca, búsqueda "contiene" escapando `% _ [` | listas grandes, sin inyección por LIKE | F5 |
| 16 | Caché (output caching / HybridCache) para catálogos y resolución de tenants | latencia y carga en la base | F5 |
| 17 | Operaciones largas con `202 Accepted` + endpoint de estado | alta de tenant dedicado y migraciones no bloquean el request | F4 |
| 18 | Ciclo de vida del tenant: baja, exportación de datos, archivado/borrado, respaldo y restauración por tenant | dar de alta es solo la mitad del problema | F4, F9 |
| 19 | Auditoría con `SaveChangesInterceptor` (quién, cuándo, qué, JSON) | trazabilidad por tenant | F7 |
| 20 | Outbox + `BackgroundService` | eventos confiables; prepara webhooks y Service Bus | F7 |
| 21 | Pruebas: unitarias (dominio sin base), integración con SQL Server real (Testcontainers), arquitectura | RLS, constraints y migraciones solo se prueban contra SQL Server real | **todas**, F8 |
| 22 | Resiliencia: estrategia de ejecución de EF, resilience para HTTP saliente | fallos transitorios | F9 |
| 23 | Escalar a varias instancias: caché distribuida, rate limiting distribuido, llaves de Data Protection persistidas, contador de órdenes seguro | con dos instancias, lo que vive en memoria deja de funcionar | F9 |
| 24 | Endurecimiento: logins de mínimo privilegio, secretos fuera del repo, headers de seguridad, límites de tamaño, redacción de datos sensibles en logs | superficie de ataque | F9 |
| 25 | Observabilidad de datos: instrumentación de EF/SqlClient, `TenantId` en logs y traces, métricas propias, health por tenant | diagnosticar por tenant | F3, F9 |
| 26 | Seguridad de la cadena de suministro: paquetes vulnerables, Dependabot, CodeQL, escaneo de secretos | la mayoría de los incidentes entran por dependencias | F10 |
| 27 | Entrega: Dockerfile, docker-compose o .NET Aspire, CI, `efbundle` para migrar tenants | despliegue repetible | F10 |
| 28 | Cliente TypeScript generado desde OpenAPI (NSwag o Kiota) | front y API nunca vuelven a desalinearse | carril Angular |
| 29 | IA: asistente con function calling por tenant | paso 11 acordado | F11 |
| 30 | Azure (ADR 14): Container Apps, Azure SQL, Service Bus, Functions isolated, Blob Storage, Key Vault, App Insights, Managed Identity + RBAC, Bicep, CI/CD con OIDC | desplegar sin secretos ni connection strings, con infraestructura como código | F12 |
| 31 | Casos de uso del producto con criterios de aceptación (`docs/casos-de-uso.md`) | sin reglas de negocio escritas, F6 se inventa sobre la marcha | F0.5 |
| 32 | Guía de estilo de la API (`docs/guia-api.md`) | cada fase sigue la misma convención; los agentes no se desvían | F0 |
| 33 | Generador de datos de demostración realistas (Bogus), por tenant | probar paginación y rendimiento con volumen, pruebas y demos | F2, F5 |
| 34 | El proyecto como portafolio: README con diagrama, decisiones, arranque con un comando, demo | un reclutador lee el README, no el código | todas |
| 35 | Proveedor de identidad real y mapeo usuario → tenant → permisos (ADR 13) | sin él no hay login real ni claims confiables | F3, A1 |
| 36 | GraphQL de solo lectura (Hot Chocolate) como laboratorio | saber cuándo conviene GraphQL frente a REST, con la evidencia de haberlo implementado | Lab GraphQL |

## 3. Decisiones de arquitectura (ADR resumidos)

1. **Capas.** `OrderFlow.Domain` (entidades con comportamiento, enums, reglas e invariantes; sin EF) ·
   `OrderFlow.Application` (servicios, validadores, interfaces como `ITenantContext`, `IPermissionService`, y los
   Request/Response en su carpeta `Contracts/`) ·
   `OrderFlow.Infrastructure` (DbContexts, configuraciones, migraciones, repositorios, tenancy, aprovisionamiento) ·
   `OrderFlow.Api` (host) · `OrderFlow.SharedKernel` (tipos sin dependencias que comparten todas las capas, como
   `DomainValidationException`; la API lo referencia en lugar de Domain, ADR-020). Cada capa expone un `AddXxx()`; el host llama uno solo (`AddOrderFlow()`, del proyecto
   `OrderFlow.Composition`, que une Application e Infrastructure; ver ADR-017 en `docs/decisiones.md`) y tiene
   `DisableTransitiveProjectReferences`. Pruebas: `OrderFlow.UnitTests`, `OrderFlow.IntegrationTests`,
   `OrderFlow.ArchitectureTests`. Configuración común en `Directory.Build.props` y versiones en `Directory.Packages.props`.
   *No hay proyecto `Contracts` separado:* solo se justificaría si otro cliente .NET compartiera los DTOs; el front usa
   un cliente TypeScript generado del OpenAPI, así que vivirían duplicados sin beneficio.
2. **Persistencia.** EF Core 10 + SQL Server, **Code First con migraciones**. `CatalogDbContext` (base
   `OrderFlowCF_Catalog`) y `TenantDbContext` (base compartida `OrderFlowCF_Shared` y una `OrderFlowCF_<Slug>` por
   tenant dedicado), cada uno con sus migraciones. Lo que EF no modela va en migraciones con `migrationBuilder.Sql` y su
   `Down`, y se limita a **proteger integridad sin decidir negocio**: la política RLS, el procedimiento atómico del
   contador de órdenes y un trigger que impide UPDATE/DELETE en el ledger de inventario (declarado con `HasTrigger`).
   **No hay triggers que calculen totales, muevan stock ni escriban historial:** eso es del dominio (ADR 12).
   Fechas `datetime2`/`DateTimeOffset` en UTC; dinero `decimal(18,2)`.
3. **Tenancy.** El tenant viaja en el JWT (claim `tenant`), nunca en la ruta ni en el body. Un middleware lo resuelve
   contra el catálogo (con caché) y llena `ITenantContext`. `TenantDbContext` toma la cadena según el tenant; un
   `DbConnectionInterceptor` fija `SESSION_CONTEXT('TenantId')` con `@read_only = 1`. Defensa en profundidad: RLS en
   SQL **y** filtro global de EF. **Se introduce en dos pasos:** F3 resuelve solo tenants de la base compartida;
   F4 agrega el enrutamiento a bases dedicadas junto con su alta. El modelo híbrido es la decisión más costosa del
   diseño (duplica la matriz de pruebas y el enrutamiento), así que entra cuando lo compartido ya está probado.
4. **Dos identidades de base.** La app usa una identidad de mínimo privilegio (lectura/escritura y ejecución en su
   base); el aprovisionamiento usa una identidad con permiso para crear bases (en Azure SQL, el rol de servidor
   `##MS_DatabaseManager##`) que solo inyecta el servicio de alta. Con Azure SQL (ADR 15) ambas son **identidades de
   Entra ID**, sin contraseñas: en desarrollo tu cuenta (`az login`), en Azure Managed Identities. Nunca `sa` ni
   logins SQL con contraseña; Docker local solo para pruebas y referencia.
5. **Contratos.** Entra un `XxxRequest`, sale un `XxxResponse`; las entidades no cruzan el servicio. Enums como texto.
   Listas en un sobre `{ items, page, pageSize, totalCount }`. El OpenAPI es la fuente del cliente TypeScript.
6. **Errores.** Un único manejador global; el dominio lanza excepciones tipadas (`NotFound`, `Conflict`,
   `BusinessRule`, `Forbidden`) que se traducen a ProblemDetails con `type` (URI documentada en `docs/errores.md`),
   `title`, `status`, `traceId`. Ningún try/catch que oculte fallos.
7. **Seguridad.** Fallback policy (todo autenticado). Roles para el grueso (`TenantUser`, `TenantAdmin`,
   `PlatformAdmin`) y **permisos por recurso** para acciones sensibles (cancelar orden, ver costos, ajustar inventario),
   evaluados en el servicio, no en el controlador. Rate limiting por usuario y por tenant.
8. **Migraciones en producción.** La app no migra sola al arrancar. Se migra con el endpoint de administración
   (operación larga con 202) o con un `efbundle` en CI, tenant por tenant, registrando el resultado.
9. **Operaciones largas.** Todo lo que pueda tardar más de unos segundos responde `202 Accepted` con `Location` a
   `/api/v1/operations/{id}`, se ejecuta en un `BackgroundService` y su estado queda consultable.
10. **Escalabilidad.** La API es sin estado: caché, rate limiting y llaves de Data Protection deben funcionar con N
    instancias. Mientras corra una sola instancia se usan las implementaciones en memoria, detrás de abstracciones que
    permitan cambiarlas por Redis sin tocar el resto.
11. **Lo que NO hacemos** (y por qué):
    - **Microservicios:** a esta escala un monolito modular bien separado es más robusto; partir agrega red,
      despliegues y consistencia eventual sin beneficio.
    - **CQRS completo con MediatR o event sourcing:** resuelven problemas que OrderFlow no tiene; MediatR además cambió
      a licencia comercial. Separar servicios de lectura y escritura da el 80% del beneficio.
    - **GraphQL como API principal:** la API pública es REST (cachable, simple de autorizar por endpoint, cliente
      generado del OpenAPI). GraphQL se explora en un **laboratorio de solo lectura** (sección 4, Lab GraphQL) para
      decidir con evidencia; si el laboratorio demuestra que conviene para algún consumidor, se propone como nuevo ADR.
    - **HATEOAS:** casi ningún cliente lo usa.
    - **Repositorio genérico sobre EF:** EF ya es repositorio y unidad de trabajo; repositorios específicos por
      agregado sí, genérico no.
    - **Lógica de negocio en procedimientos almacenados o triggers:** en la base solo queda lo que protege integridad
      sin decidir negocio (constraints, FKs, RLS, contador atómico, ledger inmutable). Una regla en dos lugares
      termina contradiciéndose, y con EF un trigger que cambia columnas deja la entidad en memoria desactualizada.
    - **Proyecto `Contracts` separado:** ver ADR 1.
12. **El dominio es dueño de las reglas.** Las entidades tienen comportamiento, no solo propiedades: `Order.AddItem()`
    recalcula el total y valida existencia y duplicados; `Order.ChangeStatus()` valida la transición contra la máquina
    de estados y registra el `OrderStatusHistory`; los movimientos de inventario se crean desde el dominio y el
    servicio los persiste con la orden en una sola transacción. Setters privados y constructores que garantizan un
    estado válido. Cada regla RN-xx de los casos de uso se prueba con pruebas unitarias del dominio, sin base de
    datos; las pruebas de integración verifican que la persistencia no la rompe.
13. **Identidad.** La API no emite tokens: confía en un proveedor de identidad. Desarrollo: `dotnet user-jwts`.
    Para login real (A1 en adelante) se elige en F3 entre **Keycloak en Docker** (recomendado para el portafolio:
    local, gratuito, multi-realm), **Microsoft Entra External ID** (encaja con el camino a Azure de F12) o un emisor
    propio mínimo solo para la demo. El token lleva `sub`, `tenant` (slug) y roles; los **permisos finos** se
    resuelven en la API contra el catálogo (usuario ↔ tenant ↔ permisos) con caché, para no inflar el token ni
    depender de que el proveedor los conozca. Un usuario pertenece a un solo tenant (salvo `PlatformAdmin`).
14. **Plataforma Azure (F12).** Detalle de servicios, costos y comandos en `docs/azure.md`.
    - **Cómputo:** la API en **Azure Container Apps** (misma imagen Docker de F10; escala a cero). Los consumidores de
      eventos en **Azure Functions, modelo isolated, .NET 10, plan Flex Consumption**. El modelo in-process está en
      retiro, el plan Linux Consumption también (sin funciones nuevas desde 2025, retiro en 2028) y el soporte de
      .NET 8 y 9 en Functions termina en noviembre de 2026: se arranca directo en .NET 10 y Flex.
    - **Datos:** **Azure SQL Database desde F1** (ADR 15): free tier para el catálogo y la base compartida; un tenant
      dedicado = una base creada con SKU explícito, con **elastic pool** como opción de producción cuando haya varios.
      **Blob Storage** para las exportaciones de tenant de F4. Cosmos DB descartado: el modelo es relacional y la RLS
      es de SQL Server.
    - **Mensajería:** el Outbox de F7 publica en **Service Bus** (topic por tipo de evento); la Function lo consume.
      Storage Queues solo si se necesitara algo más barato y sin topics.
    - **Identidad de servicios:** **Managed Identity con RBAC en todo**, nada de connection strings ni llaves en
      configuración. Roles mínimos por recurso (p. ej. `Key Vault Secrets User`, `Storage Blob Data Contributor`,
      `Azure Service Bus Data Sender/Receiver`, usuario de base de datos ligado a la identidad). En código,
      `DefaultAzureCredential`: en local usa tu sesión de Visual Studio o `az login`; en Azure, la Managed Identity.
    - **Secretos y configuración:** **Key Vault** leído como `IConfiguration`
      (`Azure.Extensions.AspNetCore.Configuration.Secrets`); solo para lo que no admita Managed Identity.
    - **Observabilidad:** **Application Insights** vía la distro `Azure.Monitor.OpenTelemetry.AspNetCore`. Como F0 ya
      instrumenta con OpenTelemetry, cambiar de exportador no toca el código de la aplicación.
    - **Infraestructura como código:** **Bicep** (nativo de Azure; Terraform como alternativa si hiciera falta
      multinube). La CLI sirve para aprender y explorar; lo que se queda, en Bicep.
    - **CI/CD:** GitHub Actions con **credenciales federadas OIDC** contra Entra ID (sin secretos de Azure en el
      repo); despliegue de la imagen a Container Apps y migraciones por tenant con `efbundle`.
    - **Costos:** **alerta de presupuesto** en la suscripción desde el primer día; un resource group por entorno para
      borrarlo completo al terminar de practicar.
    - **Opcional, fuera del núcleo:** API Management (el equivalente a lo que haces en MuleSoft; buen laboratorio de
      políticas, cuotas y versiones), Durable Functions (candidata natural para orquestar el alta de un tenant
      dedicado), App Service (alternativa más simple a Container Apps).
15. **La base de datos vive en Azure SQL desde F1.** Las bases `OrderFlowCF_*` no se crean en Docker sino en un
    servidor lógico de Azure SQL de la suscripción personal (cuenta gratuita creada el 2026-11-08, con presupuesto de
    10 USD/mes y alertas de costo real y pronóstico).
    - **Servidor:** autenticación **solo Entra ID** (sin logins SQL); administrador de Entra = tu cuenta; regla de
      firewall con tu IP (se actualiza si cambia). Definido en **Bicep** desde F1 (`infra/`), no a mano.
    - **Catálogo y compartida:** **free tier** (hasta 10 bases por suscripción, 100,000 vCore-segundos y 32 GB al mes
      cada una) con el comportamiento **"pausar hasta el mes siguiente"** al agotar la cuota: costo cero garantizado.
    - **Tenants dedicados (F4):** el servicio de alta crea la base con **SKU explícito y barato**
      (`CREATE DATABASE … (EDITION = 'Basic', SERVICE_OBJECTIVE = 'Basic', MAXSIZE = 2 GB)`) y solo después aplica
      `MigrateAsync`. **Nunca se deja que EF cree la base**: usaría el SKU por defecto (General Purpose provisionado,
      cientos de dólares al mes). Crear una base en Azure es asíncrono, lo que encaja con el `202 Accepted` del ADR 9.
      Los tenants de prueba se dan de baja al terminar cada sesión. En producción la respuesta sería un elastic pool.
    - **Conexión:** `Authentication=Active Directory Default` (tu `az login` en desarrollo, Managed Identity en
      Azure), `Encrypt=True`, `Connect Timeout=60` y **`EnableRetryOnFailure` desde F1**: la base free tier se pausa tras
      15 minutos sin uso y la primera conexión tarda en despertarla. Con reintentos activos, las transacciones explícitas
      se ejecutan dentro de `Database.CreateExecutionStrategy()` (F6).
    - **Restricciones de Azure SQL Database que el diseño ya respeta:** sin consultas entre bases (cada contexto se
      conecta a su base), sin `USE`, sin SQL Agent. RLS, `SESSION_CONTEXT`, tablas temporales y columnas calculadas
      funcionan igual que en SQL Server 2022.
    - **Lo que se queda en Docker local:** las **pruebas de integración** (Testcontainers; nunca contra Azure: rapidez,
      costo y aislamiento) y las **bases de referencia** (`OrderFlow`, `OrderFlow_*`, `OrderFlowCatalog`).
    - **MCP:** dos servidores en Claude Code: `sqlserver` (Docker local, referencia) y `sqlserver-azure` (servidor de
      Azure con Entra), para revisar las bases nuevas y compararlas con la referencia.
    - **Hábitos de costo:** cerrar SSMS y Azure Data Studio al terminar (una conexión abierta impide la pausa y consume
      cuota); alerta en la métrica *Free amount remaining*; borrar tenants dedicados de prueba.
    - **Alternativas descartadas:** todo en Docker hasta F12 (se pierde la práctica de nube real durante cuatro meses);
      pool de bases free precreadas para dedicadas (costo cero pero lógica de asignación que no aporta a F4); dedicadas
      en Docker y el resto en Azure (dos entornos mezclados).

## 4. Plan por fases

**Definición de terminado de cada fase:** compila sin advertencias, pruebas de la fase verdes (unitarias e
integración), `.http` con casos felices y negativos, nota en `docs/decisiones.md`, **README actualizado** (sección 7),
endpoints nuevos conformes a `docs/guia-api.md`, y **cierre de entrevista** (sección 6). No se empieza una fase sin
aprobar la anterior.

### Bloque 1 — Núcleo (objetivo: listo para entrevistas)

#### F0 — Esqueleto del host
Solución con los cuatro proyectos del ADR 1 más los de prueba; `Directory.Build.props` (nullable, analizadores, advertencias como errores), `Directory.Packages.props`,
`.editorconfig`; DI por capa; fronteras; ProblemDetails + manejador global; middleware de logging; JWT dev; fallback
policy; CORS; rate limiting; timeouts; health **liveness/readiness/startup**; OpenTelemetry; OpenAPI + Swagger UI;
versionado `/api/v1`; options con `ValidateOnStart`; `TimeProvider` registrado; prueba de arquitectura de fronteras.
Además: **`docs/guia-api.md`** (sección 8) y el **README inicial** del repositorio (qué es, cómo levantarlo, diagrama
de capas).
*Listo cuando:* `/health/live` y `/health/ready` responden, un endpoint protegido da 401/403/200 según el token, la
prueba de arquitectura falla si `Api` referencia `Infrastructure`, y alguien que clone el repo lo levanta siguiendo
solo el README.

#### F0.5 — Casos de uso del producto
`docs/casos-de-uso.md` (sección 9): actores y permisos, flujos de catálogo, clientes, órdenes e inventario, reglas de
negocio numeradas (RN-01, RN-02…) y criterios de aceptación en formato *Dado / Cuando / Entonces*. Sin código.
El esquema de F2 y las reglas de F6 se derivan de aquí; cada prueba de F6 cita la regla que verifica.
*Listo cuando:* cada caso de uso tiene actor, flujo principal, alternativos y criterios de aceptación, y las preguntas
abiertas están resueltas o marcadas como decisión pendiente.

#### F1 — Catálogo Code First en Azure SQL
**Arranque de Azure (ADR 15):** resource group `rg-orderflow-dev`; servidor lógico de Azure SQL con autenticación solo
Entra (administrador = tu cuenta); regla de firewall para tu IP; bases free tier `OrderFlowCF_Catalog` y
`OrderFlowCF_Shared` con "pausar al agotar"; todo definido en `infra/main.bicep` y desplegado con
`az deployment group create`. Alerta de pronóstico en el presupuesto y alerta en *Free amount remaining*. MCP
`sqlserver-azure` registrado en Claude Code.
**Código:** `CatalogTenant` con `Status` (`TenantStatus`, adelantado a F1 el 2026-11-27: estado inicial por modelo y reglas de `Activate()`/`Deactivate()`, ver F4) y `DomainConflictException` en el SharedKernel, `CatalogDbContext` + configuración Fluent, cadena con `Authentication=Active Directory
Default`, `EnableRetryOnFailure` y timeout de 60 s; primera migración aplicada a `OrderFlowCF_Catalog` en Azure;
primera prueba de integración con Testcontainers (local). Con los primeros tipos en `OrderFlow.Domain`, se quita
`.WithoutRequiringPositiveResults()` de la regla de Domain en `LayerDependencyTests`, para que vuelva a verificar algo.
`DomainValidationException` vive en `OrderFlow.SharedKernel` desde que nace (ADR-020), con sus dos pruebas de arquitectura.
*Listo cuando:* `catalog.Tenants` en Azure tiene PK, UNIQUE de slug y de `PublicId` (ADR-019), CHECK de formato, defaults y rowversion (verificado
con el MCP `sqlserver-azure`); la migración se aplicó desde tu PC **sin ninguna contraseña**; borrar el resource group y
volver a desplegar los Bicep recrea servidor y bases; la prueba de integración aplica la migración en un contenedor
vacío; y el costo del mes sigue en 0.
Estimado: 12–15 horas (incluye el arranque de Azure).

#### F2 — Esquema del tenant Code First
OrderStatuses, TenantOrderCounters, Categories, Customers, Products (temporal), Orders, OrderItems, OrderStatusHistory,
InventoryMovementTypes, InventoryMovements, AuditLog. FKs compuestas con `TenantId`, índices únicos y filtrados,
columnas calculadas persistidas, datos de referencia con `HasData`, tipos de fecha y dinero según ADR 2, y de llaves según ADR-019 (`bigint` en las tablas de alto volumen). Migración con
RLS, procedimiento del contador y trigger de inmutabilidad del ledger (`HasTrigger` solo ahí).
**Modelo de dominio rico (ADR 12):** `Order` con `AddItem`, `RemoveItem` y `ChangeStatus`; máquina de estados;
`Product` con ajuste de existencia que produce el movimiento de ledger; constructores y setters que impiden estados
inválidos. Pruebas unitarias del dominio para cada regla RN-xx disponible, sin base de datos.
**Errores del dominio:** cuando `Product` y `Order` repitan el patrón de `CatalogTenant.Create` (juntar los errores por
campo y lanzar `DomainValidationException`), se extrae una clase `DomainErrors` en Domain (`When(condición, campo,
mensaje)` + `ThrowIfAny()`): regla de tres, no antes. Las precondiciones que solo pueden fallar por un bug (un argumento
null) usan los *throw helpers* de .NET (`ArgumentNullException.ThrowIfNull`, `ArgumentOutOfRangeException.ThrowIf…`),
sin paquete de guard clauses.
Además: **generador de datos de demostración** con Bogus (proyecto o herramienta `OrderFlow.Seeder`): por tenant,
volumen configurable (p. ej. 500 clientes, 200 productos, 5 000 órdenes con líneas y movimientos coherentes), semilla
fija para que sea reproducible; nunca corre en producción.
*Listo cuando:* las migraciones están aplicadas a `OrderFlowCF_Shared` en Azure; aplicadas también a una base
local de comparación (`OrderFlowCF_Compare` en Docker), `compare_schemas` contra la `OrderFlow` actual muestra solo
diferencias explicadas (las esperadas:
los triggers de total, stock e historial ya no existen porque su lógica pasó al dominio); las pruebas de integración
verifican RLS, constraints y la inmutabilidad del ledger; las pruebas unitarias cubren total, transiciones y movimientos;
y el generador llena un tenant de prueba **usando los métodos del dominio**, respetando todas las reglas.
⚠ F2 y F3 son el tramo donde más fácil es perfeccionar en lugar de avanzar: si F2 pasa de 25 horas, se recorta.

#### F3 — Tenancy en tiempo de ejecución (base compartida) e identidad
**Decisión de identidad (ADR 13):** elegir proveedor, levantarlo (si es Keycloak, en el docker-compose) y documentar
cómo se emite el claim `tenant` y los roles. Tablas de usuarios y permisos por tenant en el catálogo.
Claim `tenant`, middleware de resolución con caché, `ITenantContext`, interceptor de `SESSION_CONTEXT`, filtro global,
`TenantId` en logs y traces; `IPermissionService` contra el catálogo con caché. **Solo tenants de la base compartida;**
las dedicadas llegan en F4.
*Listo cuando:* pruebas con dos tenants de la base compartida demuestran aislamiento; un token emitido por el proveedor
elegido funciona de punta a punta; token sin tenant o con tenant inactivo → 403; un usuario sin el permiso requerido →
403 aunque el recurso sea de su tenant.

**Notas para arrancar F3** (anotadas en F0; insumo para el ADR 13, nada está decidido):
1. **Spike de 1–1.5 h, rama `lab/keycloak`, no se mezcla a `main`:** Keycloak en Docker
   (`quay.io/keycloak/keycloak start-dev`), realm `orderflow`, rol `PlatformAdmin`, client `orderflow-cli` con
   *Direct access grants* (solo para el laboratorio), mappers **Audience** (`orderflow-api`) y **User Realm Role** como
   claim plano `roles`; token con `curl.exe` (password grant) y la API configurada **solo por configuración** en un perfil
   `https-keycloak` (`Authority`, `ValidIssuer`, `ValidAudiences`, `RequireHttpsMetadata=false` solo en local).
   Objetivo: ver un token RS256 validado con la llave pública descargada del proveedor (JWKS). Fallos típicos: audience,
   issuer o roles anidados en `realm_access`.
2. **Escenario recomendado para el ADR 13: Microsoft Entra External ID**, un solo tenant externo:
   - App roles de la API: `PlatformAdmin`, `TenantAdmin`, `TenantUser` (claim `roles`).
   - Claim `tenant` agregado al emitir el token por una **extensión de autenticación personalizada** que consulta el
     catálogo (Azure Function con Managed Identity en F12); el tenant viaja firmado en el token.
   - Nadie se registra solo: el `TenantAdmin` invita usuarios (`POST /api/v1/users/invitations` vía Microsoft Graph, F4).
   - SSO federado opcional para clientes que lo pidan; MFA con la app Authenticator, **nunca SMS** (se cobra).
   - Angular con MSAL (Authorization Code + PKCE) en A1. Costo esperado: $0 dentro del nivel gratuito (revisar precios).
   - **Alternativa a registrar:** Keycloak con *Organizations* (tenants nativos), común fuera del ecosistema Microsoft;
     en Azure requiere hospedaje y PostgreSQL de pago.
3. **Desarrollo y pruebas sin el proveedor:** `dotnet user-jwts create --role TenantUser --claim tenant=acme` (y otro con
   `tenant=globex`) para probar aislamiento en local; las pruebas de integración usan tokens firmados localmente y nunca
   llaman al proveedor real.
4. **Máquina a máquina (ConsultPro, sección 6.1):** Salesforce llama a la API con *client credentials*, sin usuario. El
   ADR 13 confirma que el tenant de Entra elegido emite tokens de aplicación con *app roles* (`Tenants.Provision`); si
   el tenant externo no lo permite, la app de Salesforce se registra en el tenant de trabajo.

#### F4 — Tenants dedicados y ciclo de vida por endpoint
**Enrutamiento a bases dedicadas:** la cadena de `TenantDbContext` se elige según el modelo del tenant en el catálogo;
las pruebas de aislamiento de F3 se repiten con un tenant dedicado.
**Creación de bases dedicadas en Azure (ADR 15):** el servicio de alta ejecuta `CREATE DATABASE` con SKU explícito
(Basic), espera a que la base esté en línea (operación asíncrona, de ahí el 202) y luego aplica `MigrateAsync` y la
semilla. La identidad de aprovisionamiento tiene `##MS_DatabaseManager##` en el servidor; la de la app no.
`POST /api/admin/tenants` (compartido o dedicado; dedicado responde **202** con operación consultable; idempotente por
`Idempotency-Key`), `POST /api/admin/tenants/migrate` (202, todas las bases pendientes), `GET /api/v1/operations/{id}`,
`GET /api/admin/tenants`, desactivar, **exportar datos del tenant**, **dar de baja** (archivar o eliminar su base con
confirmación explícita). Cadena de administración separada. Health por tenant.
**Errores del dominio en la API:** `DomainValidationExceptionHandler` (`IExceptionHandler`) traduce
`DomainValidationException` a un `ValidationProblemDetails` 400, con la misma forma que un error de validación del DTO;
se registra **antes** del `GlobalExceptionHandler` y no se registra como error en el log. La API ve la excepción por
`OrderFlow.SharedKernel` (ADR-020), nunca por Domain: las entidades no llegan a un controller.
**Para ConsultPro (Salesforce, sección 6.1):** `GET /api/admin/tenants/{id}/status` con el estado de aprovisionamiento
(`Requested`, `Provisioning`, `Active`, `Failed`, `Inactive`, con el motivo si es `Failed`) y la salud del tenant; lo
consultan el Queueable de Salesforce después del 202 y, más adelante, la action de Agentforce. El alta acepta
`Idempotency-Key` y la guarda en una columna nueva del catálogo (`ExternalReference`, índice único filtrado). **Estado del tenant (diseñado el 2026-11-27; enum, estado inicial, `Activate`/`Deactivate` y `DomainConflictException`
implementados en F1):** `TenantStatus` (`Requested = 1`, `Provisioning`, `Active`, `Failed`, `Inactive`, sin 0, nombres exactos del contrato)
reemplaza a `IsActive` (que puede quedar calculada, sin columna). Compartido nace `Active`; dedicado, `Requested`.
`Activate()`/`Deactivate()`: mismo estado = no-op (reintentos seguros); desde `Requested`, `Provisioning` o `Failed`
lanzan `DomainConflictException` (SharedKernel, reutilizable en las transiciones de órdenes de F6), que un
`DomainConflictExceptionHandler` traduce a 409 (este handler sí es de F4). F4 agrega las transiciones del aprovisionamiento (`Requested → Provisioning →
Active` o `Failed`, con el motivo). El contrato
completo está en la sección 6.1. El alta y el estado aceptan, además de `PlatformAdmin`, un
token de aplicación con el app role `Tenants.Provision` (mínimo privilegio: no migra, no exporta, no da de baja). Se
prueba con tokens locales; el registro real en Entra llega en F12a. El OpenAPI de estas dos rutas se congela al cerrar
F4: es el contrato del mock de Salesforce.
*Listo cuando:* crear un tenant dedicado por la API deja una base idéntica a la plantilla (0 diferencias), un usuario
de ese tenant opera contra su propia base con el mismo comportamiento que uno compartido, repetir la llamada no duplica
nada, la base dedicada quedó en el SKU Basic (no en el de por defecto), y la baja de un tenant de prueba deja su
exportación, ninguna fila suya en la base compartida y su base eliminada de Azure; y un token con solo
`Tenants.Provision` crea un tenant y consulta su estado, pero recibe 403 en migrar, exportar y dar de baja.

#### F5 — Lecturas
Categorías, productos (incluido historial temporal), clientes, órdenes con detalle. Sobre de paginación, filtros, orden
por lista blanca, búsqueda "contiene" con escape, proyecciones, `AsNoTracking`, output caching en catálogos.
*Listo cuando:* `.http` cubre paginación, límites, filtros, orden y búsqueda; `explain_query` confirma uso de índices
**con el volumen del generador** (no con 10 filas).

#### F6 — Escrituras y reglas de negocio
Alta/edición de clientes, productos, categorías; orden con líneas en una transacción: el **servicio orquesta** (carga,
llama al dominio, obtiene el OrderNumber del contador, persiste orden + líneas + movimientos + historial en un solo
`SaveChanges`, dentro de la estrategia de ejecución de EF por los reintentos del ADR 15) y el **dominio decide**
(total, existencia, transiciones); máquina de estados (409); FluentValidation; errores tipados y `docs/errores.md`; permisos por recurso
en acciones sensibles; `ETag`/`If-Match` → 412; `Idempotency-Key` en `POST /orders`.
*Listo cuando:* pruebas cubren sobreventa (rechazada), transición inválida (409), edición concurrente (412), acción sin
permiso (403) y reintento con la misma `Idempotency-Key` (misma respuesta, sin duplicar); **cada regla RN-xx de
`docs/casos-de-uso.md` tiene al menos una prueba que la cita**.

### Bloque 2 — Profundización

#### F7 — Auditoría y eventos
*Se adelanta al inicio del Bloque 2 (justo después de F12a) porque el envío de uso a Salesforce depende del Outbox; sección 6.1.*
*Incluye el registro de accesos por usuario y mes (`UserMonthlyAccess`) para el MAU que pide Salesforce.*
`SaveChangesInterceptor` → `AuditLog`; Outbox en la misma transacción; `BackgroundService` que la despacha.
*Listo cuando:* crear y modificar una orden deja auditoría y un evento despachado.

**Candidata para ampliar F7** (anotada en el repaso de F0, 2026-11-16; no está aceptada: se decide al llegar a F7 y se
registra en un ADR con costo y alternativas).

| Idea | Qué hace | Tecnología |
| --- | --- | --- |
| Correo *"Tu pedido fue registrado"* como consumidor del Outbox | el `BackgroundService` envía el correo después de que el pedido y su evento se guardaron en la misma transacción; nunca dentro del request (evita el *dual write*) | `IEmailSender` en Application, Azure Communication Services Email en Infrastructure, Mailpit o smtp4dev en desarrollo; plantilla localizada con el idioma del tenant o del usuario; idempotente por el id del evento |

#### F8 — Calidad continua
Completar la suite (las pruebas ya vienen de cada fase): huecos de cobertura en lo crítico, pruebas de endpoints con
`WebApplicationFactory`, prueba de humo de carga (k6 o NBomber) con presupuesto de tiempo por endpoint.
*Listo cuando:* `dotnet test` corre todo en limpio en una máquina sin bases previas.

#### F9 — Endurecimiento y escala
Estrategia de ejecución de EF con reintentos; resiliencia HTTP; headers de seguridad; límites de tamaño; compresión;
redacción de datos sensibles en logs; logins de mínimo privilegio; secretos fuera del repo; instrumentación de
EF/SqlClient; métricas propias; **caché y rate limiting distribuidos, llaves de Data Protection persistidas, contador de
órdenes seguro con varias instancias**; respaldo y restauración por tenant documentados.
*Listo cuando:* dos instancias de la API detrás de un balanceador local se comportan igual que una.

#### F10 — Entrega y cadena de suministro
Dockerfile multi-stage; docker-compose o **.NET Aspire** (API + SQL Server + dashboard); CI con build, pruebas con
Testcontainers, `efbundle`, **paquetes vulnerables, CodeQL, escaneo de secretos, Dependabot**; guía de despliegue y de
migración de tenants.

#### F11 — IA (paso 11 acordado)
`POST /api/v1/assistant/ask` con Microsoft.Extensions.AI y herramientas tenant-aware sobre los servicios de la
aplicación, nunca SQL generado por el modelo.

**Candidatas para ampliar F11** (anotadas en F0; ninguna está aceptada: al llegar a F11 se elige alcance y se registra
en un ADR con costo y alternativas). Recomendación inicial: el asistente (1) más la 2 o la 3.

| # | Idea | Qué hace | Tecnología |
| --- | --- | --- | --- |
| 1 | Asistente con herramientas (núcleo de F11) | responde preguntas del negocio llamando a los servicios de Application | `IChatClient`, function calling |
| 2 | Búsqueda semántica de productos | encuentra productos por significado, no por palabras exactas | embeddings + búsqueda vectorial en Azure SQL |
| 3 | Órdenes desde documentos | un PDF o correo de orden de compra se convierte en una orden **propuesta**; el usuario confirma | extracción con modelo + validación del dominio |
| 4 | Servidor MCP de OrderFlow | agentes externos (Claude, etc.) usan OrderFlow como herramienta, con las mismas reglas | SDK de MCP para C# |
| 5 | Reportes en lenguaje natural | resumen periódico para el TenantAdmin | Azure Function programada (F12) + modelo |
| 6 | Sugerencias de reabastecimiento | predice agotamiento de stock; el LLM solo lo explica | ML.NET sobre el historial de inventario |
| 7 | Clasificación al dar de alta | sugiere categoría y mejora la descripción de un producto | llamada con salida estructurada (JSON) |
| 8 | Detección de anomalías | marca órdenes fuera de lo normal | reglas/estadística o ML.NET |

**Reglas para cualquier funcionalidad de IA** (no negociables):
- **Tenant:** el modelo solo ve datos del tenant del token; las herramientas pasan por RLS y el filtro global.
- **Sin SQL ni acciones libres:** el modelo solo invoca herramientas con permisos mínimos, que reutilizan los services
  y sus políticas de autorización; defensa explícita contra *prompt injection*.
- **El dominio decide (ADR 12):** la IA propone; las entidades validan igual que siempre.
- **Humano en el ciclo** para toda escritura: la IA sugiere, el usuario confirma, con `Idempotency-Key`.
- **Costo y abuso:** rate limiting por tenant para los endpoints de IA; tokens consumidos como métrica de OpenTelemetry.
- **Lo lento es asíncrono:** procesar documentos grandes responde 202 (ADR 009); `CancellationToken` y timeout en cada
  llamada al modelo.
- **Proveedor intercambiable:** `Microsoft.Extensions.AI` (`IChatClient`, `IEmbeddingGenerator`); el proveedor
  (Azure OpenAI, OpenAI, Anthropic) es configuración, con Managed Identity en Azure (F12).
- **Evaluaciones:** pruebas de calidad de respuestas (`Microsoft.Extensions.AI.Evaluation`) que corren al cambiar de
  modelo o de prompt.

#### F12 — Azure (paso 12 acordado, ADR 14)
*Se divide por ConsultPro (sección 6.1):* **F12a** (primera fase del Bloque 2) = pasos 2, 4, 5 y 7 en su versión mínima,
con URL pública; **F12b** (después de F7) = paso 6 con la Function de uso mensual; el paso 8 va enseguida, junto con F10;
lo demás (Blob Storage, exportaciones, dashboard por tenant) queda al final del Bloque 2.
1. **Fundamentos:** el resource group, el presupuesto y el servidor de Azure SQL ya existen desde F1; los Bicep de
   `infra/` crecen con el resto de los recursos.
2. **Identidad:** Managed Identity para la API y la Function; asignaciones RBAC mínimas; `DefaultAzureCredential` en
   el código.
3. **Datos:** usuarios de base de datos de Azure SQL ligados a las Managed Identities (la de la app con mínimo
   privilegio, la de aprovisionamiento con `##MS_DatabaseManager##`); migraciones aplicadas con `efbundle` desde el
   pipeline; Blob Storage para exportaciones de tenant.
4. **Secretos:** Key Vault como fuente de configuración (solo para lo que no admite Managed Identity).
5. **API:** imagen de F10 en Container Apps, con los health probes de liveness/readiness/startup de F0.
6. **Eventos:** Outbox → Service Bus → **Function isolated .NET 10 en Flex Consumption** (trigger de Service Bus);
   opcional, una segunda Function con trigger de Blob para procesar exportaciones.
7. **Observabilidad:** App Insights con la distro de Azure Monitor para OpenTelemetry; dashboard con requests, errores
   y latencia por tenant; traza distribuida API → Service Bus → Function.
8. **CI/CD:** GitHub Actions con OIDC (sin secretos de Azure en el repo): build, pruebas, imagen, despliegue y
   migraciones por tenant.
*Listo cuando:* los Bicep levantan todo desde cero con un solo despliegue; no existe ningún connection string ni llave
en la configuración de la API ni de la Function; crear una orden en la API desplegada produce un evento que la Function
procesa, visible como una sola traza en App Insights; y borrar el resource group elimina todo el costo.
Estimado: 20–28 horas (la base de datos ya vive en Azure desde F1).

### Lab GraphQL (opcional; requiere F3 y F5)
Endpoint `/graphql` de **solo lectura** con **Hot Chocolate**, en el mismo host, reutilizando los servicios de
lectura de `Application` (no consulta el `DbContext` por su cuenta). Esquema: productos, categorías, clientes y
órdenes con sus líneas.
Conceptos que se practican: esquema y tipos, resolvers sobre servicios existentes, **DataLoader** para evitar N+1,
paginación por cursor (connections), filtrado y ordenamiento controlados, **autorización** con las mismas políticas
y permisos de la API REST, y **aislamiento por tenant** igual que en REST (mismo `ITenantContext`, RLS y filtro
global). Protección contra abuso: profundidad y complejidad máximas por consulta, timeout, sin introspección fuera de
desarrollo, y persisted queries opcionales.
*Listo cuando:* una consulta de órdenes con líneas, cliente y productos genera un número acotado de consultas SQL
(verificado con logs de EF o `explain_query`); un usuario de un tenant no puede obtener datos de otro por ningún camino
del esquema; una consulta demasiado profunda o compleja se rechaza; y `docs/decisiones.md` registra la comparación
REST vs GraphQL en OrderFlow (qué ganó cada uno, en qué caso adoptarías GraphQL y por qué no es la API principal).
Estimado: 12–15 horas. Se agenda después del Bloque 1, o antes si una vacante concreta lo pide.

**Parte 2 (opcional; requiere F6): mutations.** Dos o tres mutations representativas (`createCustomer`,
`addOrderItem`, `cancelOrder`) que llaman a los **mismos servicios de escritura de `Application`**: GraphQL es otra
puerta, no otra lógica. Se practica: errores tipados en el payload (*mutation conventions* de Hot Chocolate) en lugar de
códigos HTTP, `idempotencyKey` como argumento, concurrencia con un argumento `version` y error de conflicto, y las mismas
políticas de autorización y aislamiento por tenant. *Listo cuando:* una regla de negocio violada, una transición
inválida y un conflicto de versión llegan como errores tipados; repetir la mutation con la misma `idempotencyKey` no
duplica; y el ADR de comparación REST vs GraphQL se completa con lectura **y** escritura. Estimado: 8–10 horas.

### Lab MediatR (opcional; requiere F6)
El ADR 11 deja fuera MediatR del núcleo; este laboratorio es para conocerlo con evidencia, porque aparece en muchas
vacantes y proyectos existentes. En una rama `lab/mediatr`, dos casos de uso (una lectura y una escritura) con comandos,
queries, handlers y un *pipeline behavior* (logging o validación), comparados con los servicios actuales. Se revisa la
licencia vigente antes de empezar (desde la v13 es comercial, con edición Community).
*Listo cuando:* los dos casos de uso funcionan con MediatR con las mismas pruebas que los servicios, y
`docs/decisiones.md` registra la comparación: indirección, pruebas, behaviors frente a middlewares y filtros, licencia,
y en qué escenario lo adoptarías. No se mezcla a `main`. Estimado: 6–8 horas.

### Bloque opcional (cuando el núcleo esté sólido)
- Cuotas por tenant (vecino ruidoso) y feature flags por tenant (Microsoft.FeatureManagement).
- Webhooks para tenants, firmados y con reintentos, alimentados por el Outbox.
- Exportaciones grandes en segundo plano (CSV/Excel) y streaming con `IAsyncEnumerable`.
- SLOs con alertas y correlación hacia servicios externos.

**Candidatas anotadas en el repaso de F0 y en F1 (2026-11-18; ninguna está aceptada).** Se deciden cuando el núcleo
esté terminado, con un ADR si se aceptan. No entran al Bloque 1: su alcance ya está fijado (sección 6).

| Idea | Qué aporta | Encaja en |
| --- | --- | --- |
| *Value objects* (`Currency`, `Slug`) y `Money` (monto + moneda) | reglas en un solo lugar y tipos que el compilador distingue; `Money` impide sumar monedas distintas. Se introducen cuando la regla se repita, no antes (en F1 basta un `string` validado en `Create`) | F2 o F6, con *complex types* o *value converters* de EF |
| Monedas permitidas en el catálogo | tabla `catalog.Currencies` (`Code` char(3) PK, `Name`, `IsActive`) con FK desde `Tenants`; el dominio valida la forma, el servicio de alta valida contra las monedas activas (con caché que se invalida) y la FK es la última red. Endpoints `GET/POST /api/admin/currencies` y `/{code}/activate`·`/deactivate`, sin DELETE. Debe coincidir con la multimoneda de Salesforce (M24) | **decidido para F1, en el paso del `CatalogDbContext`** (2026-11-27): ahí se crea `Currency` como value object con value converter, la tabla y la FK; los endpoints, en F4 |
| Azure API Management delante de la API | políticas, cuotas y suscripciones en el gateway; conecta la experiencia en MuleSoft (API-led) con .NET y Azure | después de F12 |
| Tiempo real con SignalR | el estado de un pedido o del alta de un tenant dedicado (202) en vivo en Angular | junto con A5 |
| Pruebas end-to-end con Playwright en Angular | flujos completos (login, lista, alta) contra la API real | después de A1 |
| Cliente móvil con .NET MAUI | login con MSAL (Authorization Code + PKCE), lista de órdenes y alta de una orden; opcional, modo offline que sincroniza con `Idempotency-Key` y `ETag`. Cliente C# **generado del OpenAPI** (Kiota o NSwag), no un proyecto `Contracts` compartido. Obliga a tomar en serio el versionado (`Deprecation`/`Sunset`): una app móvil no se actualiza cuando uno quiere. Con web y móvil pidiendo formas distintas de los datos, se reevalúa GraphQL para las lecturas con la evidencia del laboratorio | después de A3 y F6 |

Las otras candidatas están en su fase: el correo del Outbox (F7) y la telemetría desde el navegador (carril Angular).
Pendiente para F12a: `UseForwardedHeaders` (al menos `XForwardedProto`, confiando solo en la red del proxy) cuando la API
corra detrás del balanceador de Azure.

## 5. Carril Angular (en paralelo al backend)

| Paso | Contenido | Arranca después de |
| --- | --- | --- |
| A0 | Proyecto Angular (standalone, signals), estructura, ESLint, pruebas, proxy a la API | F0 |
| A1 | Login con el token, interceptor de autenticación, guard de rutas, manejo de ProblemDetails en un solo lugar | F3 |
| A2 | **Cliente TypeScript generado del OpenAPI** (NSwag o Kiota) en el build; nada de servicios HTTP escritos a mano | F5 |
| A3 | Listas con paginación del servidor, filtros, orden y búsqueda (catálogo, clientes, órdenes) | F5 |
| A4 | Formularios de alta/edición con las mismas validaciones que la API, manejo de 409/412/422 | F6 |
| A5 | Pantalla de admin de tenants: alta, seguimiento de la operación (202) y baja | F4 |
| A6 | Asistente de IA en la UI | F11 |

**Candidata para el carril Angular** (anotada en el repaso de F0, 2026-11-16; no está aceptada): telemetría desde el
navegador. Angular crea la traza con OpenTelemetry para web y envía `traceparent` solo a los orígenes de la API; la
API la continúa sin cambios de código. Requiere permitir `traceparent` y `tracestate` en `WithHeaders` de CORS, un
collector propio (nunca credenciales del backend en el navegador), muestreo agresivo en el cliente y decidir si la
API respeta el flag de muestreo que llega de internet. Encaja después de A1, ya en el Bloque 2.

## 6. Calendario y práctica de entrevistas

**Ritmo (desde el 23 de noviembre de 2026): unas 3 horas por semana para OrderFlow**, en bloques de 1–1.5 horas,
alternando con el curso de Salesforce (ConsultPro). Sin fecha límite externa: el ritmo lo marca la constancia, y las
fechas de dependencia con Salesforce (sección 6.1) sirven de referencia.

| Día | Bloque | Proyecto |
| --- | --- | --- |
| Lunes | 1–1.5 h | Salesforce: lección + lab |
| Martes | 1–1.5 h | OrderFlow: fase de la API |
| Miércoles | 1–1.5 h | Salesforce: lab + preguntas de examen |
| Jueves | 1–1.5 h | OrderFlow: continuar + pruebas |
| Viernes | ligero | Salesforce: Trailhead o repaso; **OrderFlow si va atrasado contra la sección 6.1 o si una tarea necesita un bloque largo** (un despliegue de Bicep, una migración con su prueba) |
| Sábado | — | familia |
| Domingo | 1 h | repaso de la semana, commits y bitácora de los dos proyectos |

**Bloque 1:** F0–F6 (incluida F0.5), Angular A0–A2, README de portafolio con demo y CI mínimo. F0 y F0.5 están
terminadas y F1 va a la mitad (Azure listo, falta el código del catálogo). **Quedan ≈ 150 horas: cierre estimado en
diciembre de 2027.** A3–A4 pasan al inicio del Bloque 2.

| Fase | Horas restantes | Termina (estimado) | Entregable |
| --- | --- | --- | --- |
| F1 (resto) | 6–8 | mediados de diciembre de 2026 | `CatalogTenant`, `CatalogDbContext`, migración en Azure, prueba de integración |
| F2 | 20 | febrero de 2027 | esquema por migraciones en Azure, RLS probada, modelo de dominio con sus reglas, generador |
| F3 | 25 | abril de 2027 | proveedor de identidad, tenancy (base compartida) y permisos |
| A0 | 10 | mayo de 2027 | proyecto Angular base |
| F4 | 24 | julio de 2027 | tenants dedicados en Azure; alta idempotente, estado, migración, exportación y baja (incluye lo de ConsultPro) |
| F5 + A1 | 20 | septiembre de 2027 | lecturas con volumen real; login y manejo de errores en Angular |
| F6 | 30 | noviembre de 2027 | escrituras, reglas de negocio, concurrencia, idempotencia |
| A2 + portafolio + CI mínimo | 13 | diciembre de 2027 | cliente TypeScript generado y una lista; README final y video demo; GitHub Actions con build y pruebas |

Las fechas suponen fiestas a medio ritmo (diciembre y Semana Santa). Son estimaciones: el domingo se compara el avance
contra esta tabla.

**Hitos:**
- **Postulaciones: sin fecha fija** (no hay prisa por cambiar de trabajo). Requisito mínimo recomendado: F3 terminada
  (≈ abril de 2027), cuando ya hay una historia de entrevista fuerte (Code First, dominio rico con sus reglas probadas,
  multi-tenant con RLS, identidad real, pruebas contra SQL Server real, Azure SQL con Entra y Bicep, MCP y agentes).
  Si una vacante buena aparece antes, se postula.
- **Diciembre de 2027: Bloque 1 cerrado** y portafolio publicado.
- **Bloque 2 + A3–A6:** ≈ 130–160 horas más; a este ritmo, de 2028 en adelante. Sus primeras fases siguen el orden
  de la sección 6.1 (ConsultPro).

**Reglas del calendario:** si una fase se pasa más del 30 % de sus horas estimadas, se revisa el alcance de esa fase
(no se sacrifica el ritual de entrevista ni las pruebas para alcanzar la fecha). Una semana perdida por trabajo o
familia se recorre completa; no se compensa con sesiones extra.
- **Cada fase arranca** con las preguntas de entrevista que da el agente, contestadas **en voz alta y en inglés** antes
  de escribir código.
- **Cada fase cierra** con 30 minutos de "explica lo que construiste" en inglés, como en una entrevista: qué, por qué,
  qué alternativas descartaste. Las respuestas buenas se guardan en `docs/entrevista.md` como guía de estudio.
- **Al menos una tarea por fase se escribe sin ayuda y con reloj**, como práctica de live coding; después se revisa.

### 6.1 Dependencias con ConsultPro (Salesforce)

*(Versión 8, 2026-11-21; propuesta, pendiente de revisión del arquitecto.)* OrderFlow y ConsultPro son un solo sistema:
Salesforce vende, aprovisiona, factura y da soporte; OrderFlow opera el producto. El curso de Salesforce usa mocks hasta
su módulo M13. Fechas estimadas al ritmo de la semana tipo (sección 6): unas 3 h por semana para OrderFlow y unas
3.5 h para Salesforce. Las fechas de Salesforce son estimación de este documento; **manda el calendario del curso.**
**El orden del Bloque 1 no cambia:** lo de ConsultPro entra en F4, en el cierre del Bloque 1 (CI mínimo) o al inicio
del Bloque 2.

| Pieza | Fase de OrderFlow | Lista (estimado) | Salesforce la necesita (estimado) | Holgura |
| --- | --- | --- | --- | --- |
| Contrato OpenAPI de alta y estado | F4 | julio de 2027 | M11 · octubre de 2027 | ≈ 3 meses |
| `POST /api/admin/tenants` idempotente (`Idempotency-Key`) | F4 (ya planeado) | julio de 2027 | M13 · enero de 2028 | ≈ 6 meses |
| `GET /api/admin/tenants/{id}/status` | F4 (nuevo) | julio de 2027 | M13 · enero de 2028; estable para M20 (junio de 2028) | ≈ 6 meses |
| Pipeline de CI propio (build y pruebas) | CI mínimo al cerrar el Bloque 1 | diciembre de 2027 | M16 · marzo de 2028 | ≈ 3 meses |
| OAuth *client credentials* (Entra ID), app role `Tenants.Provision` | política en F4; app registrada en F12a | enero de 2028 | M13 · enero de 2028 | justa |
| Despliegue público en Azure | F12a (primera del Bloque 2) | enero de 2028 | M13 · enero de 2028 | justa |
| Outbox | F7 (adelantada) | febrero de 2028 | M13 · enero de 2028 | ≈ −1 mes |
| Service Bus + Function de uso mensual → `Usage__c` | F12b (adelantada) | marzo de 2028 | M13 · enero de 2028 | ≈ −2 meses |
| Despliegue automático con OIDC | F12 paso 8 | abril de 2028 | M16 · marzo de 2028 | ≈ −1 mes |

**Inicio del Bloque 2, en este orden:**

| Fase | Horas | Termina (estimado) | Entregable |
| --- | --- | --- | --- |
| F12a | 15 | enero de 2028 | Dockerfile (adelantado de F10), Container Apps con URL pública HTTPS, Managed Identity, Key Vault, App Insights, `UseForwardedHeaders`; app de Salesforce registrada en Entra con `Tenants.Provision`; despliegue con Bicep desde la PC |
| F7 | 12 | febrero de 2028 | auditoría + Outbox + dispatcher + registro de accesos (MAU); Salesforce prueba el aprovisionamiento real en su M13 |
| F12b | 10 | marzo de 2028 | Service Bus (cola) + Function isolated: uso mensual por tenant → upsert de `Usage__c` |
| F10 + F12 paso 8 | 8 | abril de 2028 | escaneos en el CI; GitHub Actions con OIDC despliega a Azure |
| resto | — | 2028 en adelante | F8, F9, F11, resto de F12, A3–A6, como estaba |

**Brecha:** el envío de uso queda listo unos 2 meses después de que Salesforce llegue al M13. Recomendado: el M13 hace
primero el aprovisionamiento y deja el envío de uso para cuando F12b esté lista, con el mock hasta entonces. Si la
brecha importa, los viernes de ese tramo van a OrderFlow; otra opción es recortar F7 a solo Outbox (la auditoría
después).

**Diseño del envío de uso** (se confirma en el ADR de F12b):
1. **Cierre mensual:** un job (`BackgroundService` con `TimeProvider`, día 1 de cada mes) cuenta órdenes y usuarios
   activos por tenant y escribe un evento `TenantUsageReported` en el Outbox con la llave `<TenantId>-<yyyy-MM>`.
2. **Despacho:** el dispatcher del Outbox lo publica en la cola `usage-reported` de Service Bus.
3. **Function** (trigger de Service Bus, Managed Identity hacia Service Bus): upsert en `Usage__c` por External ID con
   la misma llave; reintentos y mensajes duplicados no crean registros nuevos.
4. **Credencial hacia Salesforce:** External Client App con *client credentials*; el secreto vive en Key Vault, porque
   Salesforce no acepta Managed Identity.

**Costo (se decide en los ADR de F12a y F12b; verificar precios vigentes antes de desplegar):**
- Service Bus **Basic** solo tiene colas; los topics requieren Standard, con cargo base mensual que no cabe en el
  presupuesto de 10 USD. Con un solo consumidor basta una cola.
- Imágenes en GitHub Container Registry (gratis para paquetes públicos) en lugar de Azure Container Registry, que cobra
  por día.
- Container Apps y Functions Flex Consumption tienen nivel gratuito mensual.

**Rutas:** la guía de la API pone la administración en `/api/admin/...`. El curso de Salesforce usa
`POST /api/admin/tenants` y `GET /api/admin/tenants/{id}/status`, no `/api/tenants`.

**Contrato acordado con ConsultPro (2026-11-20).** Lo implementa F4 (alta y estado) y F12b (uso). Cambiarlo rompe
la integración: se versiona como cualquier contrato público (guía de la API, sección 8).

| # | Tema | Acuerdo |
| --- | --- | --- |
| 1 | `Idempotency-Key` | Salesforce envía el Id de 18 caracteres de `Tenant__c`. Misma clave y mismo cuerpo → **la respuesta original** (mismo código 201/202, mismo body y `Location`), sin crear nada. Misma clave con otro cuerpo → **422** (`idempotency-key-reused`). Slug ocupado por otra clave → **409** (`tenant-slug-taken`). Dos requests simultáneos con la misma clave: el índice único resuelve la carrera y el segundo recibe la respuesta original. La clave se guarda para siempre en `ExternalReference` (no expira, a diferencia de la de órdenes). |
| 2 | Respuesta del alta | Dedicado → **202**; compartido → **201** con estado `Active` (no hay que sondear). Ambos con body `{ tenantId, slug, status }` y `Location: /api/admin/tenants/{id}/status`. `tenantId` es el `PublicId` del tenant (ADR-019): un GUID en texto de 36 caracteres; el `Id` int interno nunca sale de la API. **Salesforce, el Outbox y cualquier integración referencian solo ids públicos:** si un tenant pasa de la base compartida a una dedicada, los ids internos de sus datos cambian y el `PublicId` no. Excepción registrada en la guía de la API: para el alta de tenants, `Location` apunta al estado del tenant, no a `/api/v1/operations/{id}`. |
| 3 | Estados | `Requested`, `Provisioning`, `Active`, `Failed`, con ese texto exacto (enum serializado con `JsonStringEnumConverter`, sin política de nombres). Más adelante existe `Inactive` (tenant desactivado); Salesforce debe tolerar valores que no conoce. En `Failed`: `failure: { code, message }` con un mensaje seguro (sin detalles de SQL) y el `traceId` para soporte; el detalle completo va a los logs. |
| 4 | Tiempo máximo | OrderFlow garantiza un estado terminal (`Active` o `Failed`) en **45 minutos** o menos: si el aprovisionamiento dedicado no termina, se marca `Failed` con `code = provisioning-timeout`. Así la ventana de sondeo de Salesforce (cada 5 min, 12 intentos) siempre ve el final. El tiempo real se mide en F4 y se documenta. Mientras no es terminal, la respuesta lleva `Retry-After` en segundos, nunca mayor a 600: Salesforce lo usa como retraso del sondeo con un tope de 10 minutos. |
| 5 | Uso mensual | La Function hace `PATCH /services/data/vXX.X/sobjects/Usage__c/Usage_Key__c/{TenantId}-{yyyy-MM}` con `Tenant__r: { External_Tenant_Id__c }` en cada upsert, `Period__c` (fecha `yyyy-MM-01`), `Orders_Count__c`, `Active_Users__c` (MAU: usuarios con al menos un acceso en el mes) y `Licensed_Users__c` (usuarios habilitados al cierre del mes). `External_Tenant_Id__c` es Text(36), External ID único. Versión de la API de Salesforce fija en configuración. **Un campo sin dato se omite del JSON, nunca se manda `null`:** en el upsert de Salesforce un `null` borra el valor existente, y un reenvío podría eliminar un dato bueno (serializador de la Function con `JsonIgnoreCondition.WhenWritingNull`, solo para este payload). Si `Active_Users__c` falta, Salesforce factura con `Licensed_Users__c`. Credencial: External Client App con *client credentials* (se crea en M13), secreto en Key Vault. |
| 6 | Callback a Salesforce | Candidata, no prioritaria: al quedar `Active` o `Failed`, un evento del Outbox → Service Bus → Function publica un Platform Event en Salesforce. Reutiliza la infraestructura de F12b; se decide después de F12b. |

**Confirmado por Salesforce (2026-11-20):** `Period__c` es Date; dos campos de usuarios (MAU y habilitados); el
master-detail `Usage__c → Tenant__c` tendrá *Allow reparenting* y una validation rule que bloquea cambios reales de
padre (se verifica en M13); de acuerdo con los 45 minutos, el 201 para compartidos y el callback después de F12b.

**Consecuencia para OrderFlow (MAU):** contar usuarios con al menos un acceso en el mes exige registrar los accesos.
En F7 se agrega una tabla del catálogo `UserMonthlyAccess` (PK `UserId` + mes, con `TenantId`) que un middleware
después de la autenticación llena una vez por usuario y mes (caché en memoria para no escribir en cada request). Debe
estar en producción **antes** del primer mes que se reporte. Regla acordada: un mes sin registro completo de accesos
se reporta con `Active_Users__c` omitido (Salesforce factura con `Licensed_Users__c`); el primer MAU completo es el
primer mes calendario entero después de desplegar F7 (estimado: marzo de 2028).

## 7. El proyecto como portafolio

El repositorio se publica en GitHub y el README es un entregable que **crece en cada fase**. Un reclutador lee el
README, no el código; un entrevistador lo usa para decidir qué preguntarte.

Contenido del README (al cierre del Bloque 1):
1. Qué es OrderFlow en tres líneas y para quién.
2. Diagrama de arquitectura (capas, catálogo, base compartida, bases dedicadas, flujo de un request con el tenant).
3. Decisiones clave con enlace a `docs/decisiones.md`, incluida la sección "lo que no hice y por qué".
4. Cómo levantarlo con **un solo comando** (docker-compose o Aspire) y cómo cargar datos de demostración.
5. Recorrido de la API: crear un tenant, crear una orden, ver aislamiento entre tenants.
6. Cómo se prueba (Testcontainers, pruebas de arquitectura) y estado del CI con badge.
7. Capturas o un video corto (3–5 min) de demo, en inglés.
8. Lo que sigue (Bloque 2) y qué aprendiste.

Reglas: README en **inglés** (el mercado al que apuntas), sin secretos ni datos reales, y verificado clonando el repo
en una carpeta vacía antes de cada actualización importante.

## 8. Guía de estilo de la API (resumen; detalle en `docs/guia-api.md`)

- **Rutas:** `/api/v{version}/{recurso}` en plural y en minúsculas con guiones (`/api/v1/orders`,
  `/api/v1/inventory-movements`); subrecursos para relaciones fuertes (`/api/v1/orders/{id}/items`); acciones que no
  son CRUD como subrecurso verbal en POST (`/api/v1/orders/{id}/cancel`). Administración de plataforma bajo
  `/api/admin/…`.
- **Ids:** enteros en la ruta; el `OrderNumber` es identificador de negocio y se busca por filtro, no por ruta.
- **JSON:** camelCase; enums como texto; fechas ISO 8601 en UTC con offset (`2026-11-06T18:30:00Z`); dinero como
  número decimal con 2 decimales; nada de `null` para colecciones vacías (`[]`).
- **Listas:** parámetros `page` (desde 1), `pageSize` (máx. 100, defecto 20), `sort` (`campo` o `-campo`, solo campos
  de la lista blanca), `search` (contiene); filtros por nombre de campo (`status=Pending`). Respuesta:
  `{ items, page, pageSize, totalCount }`.
- **Códigos:** 200 lectura/actualización con cuerpo; 201 creación con `Location`; 204 sin cuerpo; 202 operación larga
  con `Location` a `/api/v1/operations/{id}`; 400 entrada mal formada; 401 sin token; 403 sin permiso o tenant
  inactivo; 404 no existe (o no es de tu tenant: nunca 403 para no revelar existencia); 409 conflicto de estado;
  412 `If-Match` no coincide; 422 regla de negocio violada; 429 límite; 5xx solo fallos del servidor.
- **Headers:** `ETag` en recursos editables; `If-Match` obligatorio en PUT/PATCH de órdenes; `Idempotency-Key` en POST
  que crean órdenes; `traceId` siempre en errores.
- **Errores:** ProblemDetails con `type` = URI de `docs/errores.md`, `title` estable, `detail` legible, `errors` por
  campo en validación.
- **Versionado:** cambios que rompen → nueva versión; la vieja se marca con `Deprecation` y `Sunset`.

## 9. Plantilla de casos de uso (`docs/casos-de-uso.md`, se llena en F0.5)

**Actores y permisos** (tabla): PlatformAdmin, TenantAdmin, Vendedor, Almacén, Consulta — qué permiso tiene cada uno.

**Por cada caso de uso:**
```
CU-07 · Crear orden
Actor: Vendedor
Precondiciones: cliente activo del tenant; productos activos con existencia.
Flujo principal: 1) ... 2) ... 3) ...
Flujos alternativos: 3a) sin existencia suficiente → ...
Reglas: RN-12 (no se vende sin existencia), RN-13 (el total es la suma de las líneas), RN-14 (OrderNumber consecutivo por tenant)
Criterios de aceptación:
  Dado un producto con 5 unidades, cuando creo una orden por 6, entonces recibo 422 con la regla RN-12 y no se crea nada.
  Dado ... cuando ... entonces ...
```

**Preguntas que deben quedar resueltas antes de F2** (decisiones de producto, no técnicas):
- ¿Hay pago en el sistema o solo se registra que la orden se pagó?
- ¿Se permiten envíos parciales? ¿Devoluciones? ¿Afectan inventario?
- ¿Se puede cancelar una orden pagada o enviada? ¿Quién puede?
- ¿Los precios se congelan al crear la orden (sí, en `OrderItems.UnitPrice`) y qué pasa si cambia el precio del producto?
- ¿Hay descuentos o impuestos por línea u orden? ¿Una sola moneda por tenant?
- ¿Qué reportes necesita un TenantAdmin (ventas por periodo, productos más vendidos, inventario bajo)?
- ¿Un cliente puede pertenecer a varios tenants? (respuesta esperada: no; es otro cliente en cada tenant)
