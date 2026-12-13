# Registro de decisiones de arquitectura (ADR)

Cada decisión importante queda aquí con su contexto y su porqué. Las decisiones **no se borran**: si una cambia, se
escribe un ADR nuevo que la reemplaza y el anterior se marca como *Reemplazado por ADR-N*.

Estados: **Propuesto** · **Aceptado** · **Reemplazado** · **Descartado**.

## Índice

| ADR | Título | Estado | Fecha |
| --- | --- | --- | --- |
| 001 | Capas y fronteras (sin proyecto Contracts) | Aceptado | 2026-11-06 |
| 002 | Persistencia: EF Core Code First; la base solo protege integridad | Aceptado | 2026-11-06 |
| 003 | Tenancy híbrido introducido en dos pasos | Aceptado | 2026-11-06 |
| 004 | Dos identidades de base de datos | Aceptado | 2026-11-06 |
| 005 | Contratos Request/Response y sobre de paginación | Aceptado | 2026-11-06 |
| 006 | Errores como ProblemDetails tipados | Aceptado | 2026-11-06 |
| 007 | Seguridad: fallback policy, roles y permisos por recurso | Aceptado | 2026-11-06 |
| 008 | Migraciones en producción fuera del arranque | Aceptado | 2026-11-06 |
| 009 | Operaciones largas con 202 Accepted | Aceptado | 2026-11-06 |
| 010 | API sin estado, preparada para N instancias | Aceptado | 2026-11-06 |
| 011 | Lo que NO hacemos | Aceptado | 2026-11-06 |
| 012 | El dominio es dueño de las reglas | Aceptado | 2026-11-06 |
| 013 | Identidad: proveedor externo (elección en F3) | Aceptado; proveedor **pendiente** | 2026-11-06 |
| 014 | Plataforma Azure | Aceptado | 2026-11-06 |
| 015 | Base de datos en Azure SQL desde F1 (free tier, solo Entra, SKU explícito para dedicadas) | Aceptado | 2026-11-08 |
| 016 | Mantener .NET 10 (LTS); no migrar a .NET 11 por ahora | Descartado (la migración) | 2026-11-10 |
| 017 | Composition root en su propio proyecto (`OrderFlow.Composition`); ajusta el ADR 001 | Aceptado | 2026-11-14 |
| 018 | El trace id viaja en todas las respuestas (header `traceresponse`) | Propuesto | 2026-11-15 |
| 019 | Tenants con `Id` int interno y `PublicId` Guid externo, generado en el dominio | Propuesto | 2026-11-21 |
| 020 | Proyecto `OrderFlow.SharedKernel`: la API traduce excepciones del dominio sin referenciar Domain; ajusta el ADR 001 | Propuesto | 2026-11-27 |

El texto de los ADR 001–015 está resumido en `docs/ARQUITECTURA.md`, sección 3; los ADR 016 a 020 están completos abajo. Al cerrar cada fase se completan aquí
los que esa fase haya puesto a prueba, con lo aprendido.

---

## Plantilla

```
## ADR-NNN · Título corto en forma de decisión
Estado: Propuesto | Aceptado | Reemplazado por ADR-XXX | Descartado
Fecha: AAAA-MM-DD · Fase: Fx

### Contexto
Qué problema o situación obliga a decidir. Hechos, restricciones, números si los hay.

### Decisión
Lo que se eligió, en una o dos frases claras.

### Alternativas consideradas
- Opción A: por qué no.
- Opción B: por qué no.

### Consecuencias
- Lo que se gana.
- Lo que cuesta o complica.
- Lo que cambia en el código, las pruebas o la operación.
```

## ADR-020 · Proyecto `OrderFlow.SharedKernel`: la API traduce excepciones del dominio sin referenciar Domain
Estado: Propuesto (pendiente de la revisión del arquitecto; ajusta el ADR 001) · Fecha: 2026-11-27 · Fase: F1

### Contexto
`CatalogTenant.Create` lanza `DomainValidationException`, y en F4 la API debe traducirla a un 400 con un
`IExceptionHandler` propio, sin tocar el `GlobalExceptionHandler`. Para eso la API necesita ver el tipo. Una referencia
Api → Domain lo permite, pero expone **todos** los tipos públicos de Domain: un controller podría recibir o regresar una
entidad (expone el `Id` interno del ADR-019, permite *over-posting* y acopla el contrato a la base). Mover la excepción a
Application no sirve: Domain no puede referenciar a Application.

### Decisión
Un proyecto nuevo, `OrderFlow.SharedKernel`, sin dependencias, con los tipos que comparten todas las capas; hoy solo
`DomainValidationException` (namespace `OrderFlow.SharedKernel.Exceptions`). Domain lo referencia y lo lanza; la API lo
referencia **en lugar de** Domain. Las entidades no existen para la API: ni compilan ni aparecen en el IntelliSense.

### Alternativas consideradas
- Referencia Api → Domain + prueba de arquitectura que solo permite el namespace de excepciones: sin proyecto nuevo, pero
  la garantía llega al correr las pruebas, no al compilar.
- Mover la excepción a Application: Domain no puede verla.
- Atrapar la excepción en Application y relanzar otra propia: duplica el tipo y el diccionario sin ganar nada.

### Consecuencias
- La garantía la da el compilador. Además, si un servicio de Application regresara una entidad, el controller no podría
  usarla sin la referencia a Domain.
- Un proyecto más (el ADR 001 rechazó `Contracts` por no justificarse; este sí protege una frontera). Solo entran tipos
  sin dependencias que todas las capas necesitan; nada de lógica ni entidades.
- Pruebas de arquitectura: SharedKernel no depende de ninguna capa; Api no depende de Domain.
- Las excepciones de casos de uso (`NotFoundException`, `ConflictException`) viven en Application, la capa que detecta
  el problema; la API las ve porque ya referencia Application.

## ADR-019 · Tenants con `Id` int interno y `PublicId` Guid externo, generado en el dominio
Estado: Propuesto (pendiente de la revisión del arquitecto) · Fecha: 2026-11-21 · Fase: F1

### Contexto
El id del tenant cumple dos papeles que piden tipos distintos. **Dentro**, `TenantId` va en cada fila y cada índice de
la base compartida (FKs compuestas, RLS con `SESSION_CONTEXT`), así que su tamaño se multiplica por todas las tablas.
**Fuera**, viaja en URLs, en respuestas, en eventos y en Salesforce (`External_Tenant_Id__c`, Text(36), sección 6.1):
un int secuencial expuesto revela cuántos clientes hay y se puede enumerar (`/tenants/1`, `/tenants/2`…). Además, el
alta idempotente y el Outbox necesitan conocer el id público **antes** de guardar.

### Decisión
`CatalogTenant` tiene dos identificadores:
- `Id` (int, identity, PK clustered): solo interno; es el `TenantId` de todas las tablas, de RLS y de los joins.
- `PublicId` (Guid v4, índice único nonclustered): el único que sale de la API. Lo genera el dominio en `Create` con
  `Guid.NewGuid()`, así que la entidad nace con su identidad pública antes de tocar la base.

La API recibe el `PublicId`, lo resuelve una vez al `Id` (el middleware de tenant lo guarda en caché) y de ahí para
adentro todo usa el int. El `tenantId` del contrato con Salesforce **es** el `PublicId`.

### Alternativas consideradas
- Solo int: índices pequeños, pero enumerable y obliga a guardar antes de conocer el id (el alta idempotente y el
  Outbox lo necesitan antes).
- Solo Guid como PK: no enumerable, pero 16 bytes en cada fila e índice de la base compartida; como clustered fragmenta
  si no es secuencial, y SQL Server ordena `uniqueidentifier` distinto a como .NET genera los v7.
- Guid generado por la base (`NEWSEQUENTIALID()`): solo se conoce después del insert; mismo problema que el int.
- Slug como id externo: es legible pero puede cambiar (renombrar al cliente); un id no debe cambiar nunca.
- `Guid.CreateVersion7()` "para que sea secuencial": SQL Server ordena `uniqueidentifier` priorizando los últimos
  bytes, así que un v7 no queda secuencial en el índice; además expone el momento de creación dentro del id público.
  Con el int como clustered, un v4 solo fragmenta su propio índice, un costo aceptable.

### Consecuencias
- Índices de la base compartida con `TenantId` de 4 bytes; el id público no se puede adivinar.
- Toda ruta, DTO y evento usa `PublicId`; el `Id` int no aparece en ningún contrato (lo verifica una prueba del
  OpenAPI o de los DTOs en F4).
- Una búsqueda extra por `PublicId` en la frontera, cubierta por el índice único y la caché del middleware.
- En F1: propiedad `PublicId` en `CatalogTenant` y `UNIQUE` en `catalog.Tenants`.
- **Integraciones solo con ids públicos.** El `Id` del tenant vive en el catálogo y no cambia, pero si un tenant pasa
  de la base compartida a una dedicada, los ids de sus datos de negocio sí cambian (cada base tiene su propia
  secuencia). Salesforce, el Outbox y cualquier integración referencian `PublicId` o ids de negocio (`OrderNumber`),
  nunca un int. Mover un tenant entre modelos no está planeado todavía; esta regla lo deja posible.
- **Tipos de llave en F2:** `TenantId` int; `bigint` para el `Id` de las tablas que crecen con todos los tenants juntos
  (`Orders`, `OrderItems`, `OrderStatusHistory`, `InventoryMovements`, `AuditLog`): 8 bytes contra 16 del Guid y sin
  el límite de ~2,100 millones del int. Los catálogos pequeños (categorías, estados) siguen en int. Las entidades que
  se expongan (clientes, productos) se evalúan en F2 con el mismo criterio de `PublicId`.
- Un `bigint` nunca sale en el JSON: JavaScript pierde precisión arriba de 2^53 y Angular leería un id equivocado.
  Otra razón para exponer solo ids públicos.

## ADR-018 · El trace id viaja en todas las respuestas (header `traceresponse`)
Estado: Propuesto (pendiente de la revisión del arquitecto) · Fecha: 2026-11-15 · Fase: F0

### Contexto
El trace id solo llegaba al cliente en el cuerpo de los errores: el `traceId` del ProblemDetails (ADR 006), que agrega
.NET y no nuestro `CustomizeProblemDetails`. Una respuesta exitosa con datos incorrectos (un 200 con roles equivocados,
un pedido con el total mal calculado) no tenía un id que reportar, y soporte tenía que buscarla por hora, ruta y
usuario. El id ya existe en cada request (el `Activity` que crea ASP.NET Core, W3C Trace Context); solo faltaba
devolverlo.

### Decisión
Toda respuesta lleva el header `traceresponse` con el id W3C del request (`00-<trace-id>-<span-id>-<flags>`). Lo
escribe `TraceResponseMiddleware`, el primero del pipeline, en `Response.OnStarting`, y la policy de CORS lo expone.

### Alternativas consideradas
- `traceId` en el cuerpo de cada respuesta: obliga a tocar cada DTO y mezcla datos de negocio con diagnóstico.
- `X-Trace-Id` o `X-Request-Id`: comunes, pero no estándar. `traceresponse` es la contraparte de `traceparent` que
  propone W3C Trace Context nivel 2.
- Escribir el header al entrar o después de `await next`: al entrar se pierde con el `Response.Clear()` del exception
  handler, y después puede ser tarde porque la respuesta ya empezó. `OnStarting` cubre los dos casos.
- Registrar el middleware más abajo (después de la autorización): los 401, 403, preflights y redirecciones saldrían
  sin el header.

### Consecuencias
- Cualquier respuesta, exitosa o no, se rastrea en logs y trazas con el id que recibió el cliente.
- En los errores, header y cuerpo traen el mismo id. `TraceResponseTests` lo protege (dos pruebas: 200 con header;
  401 con header igual al `traceId` del cuerpo).
- El id sale del `Activity` del request (`IHttpActivityFeature`), no de `Activity.Current`, que al enviar los headers
  podría ser otro span.
- Exponerlo no revela nada interno: es aleatorio y solo sirve para buscar.
- Header nuevo en el contrato: documentado en `guia-api.md` §6. Angular lo mostrará como referencia en A1.

## ADR-017 · Composition root en su propio proyecto
Estado: Aceptado (ajusta el ADR 001) · Fecha: 2026-11-14 · Fase: F0

### Contexto
El ADR 001 pide dos cosas que chocan entre sí. Por un lado, el host compone con **una sola** llamada `AddXxx()` y no
ve `Infrastructure`. Por otro, las interfaces (`ITenantContext`, repositorios) viven en `Application` y se
implementan en `Infrastructure`, así que **Infrastructure → Application**. En consecuencia, `Application` no puede
llamar a `AddInfrastructure()`, porque sería una referencia circular. En Shop esto funcionaba porque la dependencia
iba al revés (Service → Repository). Sin un cambio, el host tendría que referenciar `Infrastructure` para componer, y
la prueba de arquitectura del "Listo cuando" de F0 fallaría.

### Decisión
Un proyecto mínimo `OrderFlow.Composition` referencia `Application` e `Infrastructure` y expone `AddOrderFlow()`.
`Api` referencia solo `Composition` y `Application`, con `DisableTransitiveProjectReferences`. Ningún tipo de `Api`
puede nombrar un tipo de `Infrastructure`: el compilador lo impide y `ApiDoesNotDependOnInfrastructure` (ArchUnitNET)
lo vigila.

### Alternativas consideradas
- El host referencia `Infrastructure` solo para componer (`AddApplication().AddInfrastructure()`). Es lo más común,
  pero la frontera queda en convención: cualquier controlador podría usar un `DbContext` y solo lo detectaría una
  regla por tipos, no el compilador.
- Invertir la dependencia como en Shop (Application → Infrastructure). Obliga a sacar los puertos de `Application` y
  contradice el ADR 001.

### Consecuencias
- La frontera se cumple en dos niveles: el compilador (no compila) y la prueba (no se agrega la referencia sin
  que falle). Verificado al cerrar F0: agregar la referencia y usar `AddInfrastructure` desde `Api` hace fallar la prueba.
- Cuesta un proyecto más, que no tiene lógica, solo registro. `TimeProvider` también se registra ahí.
- Límite conocido: un `ProjectReference` que nadie usa no aparece en los metadatos y no dispara la prueba; la
  primera vez que se use un tipo, sí.

## ADR-016 · Mantener .NET 10 (LTS); no migrar a .NET 11 por ahora
Estado: Descartado (la migración) · Fecha: 2026-11-10 · Fase: F0

### Contexto
.NET 11 salió el 10 de noviembre de 2026 (STS, soporte hasta noviembre de 2028, igual que .NET 10 LTS). OrderFlow
estaba en F0, el momento más barato para cambiar: sin EF Core, sin migraciones, sin Azure. Gracias a `global.json`,
`Directory.Build.props` y CPM, el cambio era de pocas líneas.

### Decisión
Se intentó y se revirtió. OrderFlow se queda en **.NET 10** hasta que todas las dependencias tengan versión compatible.

### Alternativas consideradas
- Migrar a .NET 11 completo: `Microsoft.AspNetCore.OpenApi 11.0.0` exige `Microsoft.OpenApi` 3.x y
  `Asp.Versioning.OpenApi 10.2.3` (la última) exige 2.x → conflicto transitivo **NU1107** sin versión que cumpla ambos.
- Forzar `Microsoft.OpenApi` 3.x directo: compila, pero rompe `Asp.Versioning.OpenApi` en runtime.
- .NET 11 con `Microsoft.AspNetCore.OpenApi` 10.x: mezcla de versiones de ASP.NET Core sin soporte.
- .NET 11 sin `Asp.Versioning.OpenApi`, con transformers propios: cambio de alcance en la tarea 5.

### Consecuencias
- Hallazgo útil del intento: en `net11.0`, `Microsoft.Extensions.DependencyInjection.Abstractions` y
  `Microsoft.Extensions.Configuration.Abstractions` vienen con el framework (**NU1510**, package pruning); al migrar se
  eliminan sus `PackageReference`.
- **Condición para reabrir:** que exista `Asp.Versioning.OpenApi` 11.x (dependiente de `Microsoft.OpenApi` 3.x). Para
  .NET 10 la versión estable llegó ocho meses después del framework.
- La migración, cuando toque, es: `global.json`, `Directory.Build.props`, `Microsoft.*` en `Directory.Packages.props`,
  quitar las dos referencias podadas, y revisar los analizadores nuevos (warnings como errores).

---

## Bitácora de fases

Una entrada corta al cerrar cada fase: qué se construyó, qué decisión se tomó o cambió, qué se aprendió.

### F0 — Esqueleto del host
**Cierre: 2026-11-14 (`ok` de Alejandro).** Deuda anotada al cerrar: prueba `AnonymousEndpointsTests` (lista
blanca de `[AllowAnonymous]`, propuesta como live coding), comprobar `dotnet run` + Swagger siguiendo solo el README, y
documentar qué responde `/api/v2/me`. Construido: solución con 5 proyectos de `src` y 3 de pruebas; build
común (`Directory.Build.props`, CPM, analizadores del SDK, advertencias como errores); host con todo lo transversal
de Shop más versionado, options validadas al arrancar y tres sondas de salud. 18 pruebas (3 de arquitectura y 15 de
integración). Verificado en un clon limpio: 0 advertencias y 18/18 pruebas.
Decisiones y hallazgos:
- **ADR-017:** el proyecto `OrderFlow.Composition` es el composition root; `Api` solo llama `AddOrderFlow()` y no
  ve Infrastructure.
- Paquetes nuevos, propuestos y aceptados: `Asp.Versioning.Mvc`/`.ApiExplorer`/`.OpenApi` (MIT) y
  `TngTech.ArchUnitNET.xUnitV3` (Apache-2.0). Analizadores: solo los del SDK.
- Los paquetes `Microsoft.Extensions.*` deben ir en la misma versión mayor que el framework: en 11.0.0 reemplazaban
  en runtime a los de ASP.NET Core 10 (detectado en la revisión; regla en `CLAUDE.md`).
- CORS solo con lo que existe hoy (GET + `Authorization`); los verbos de escritura se abren en F6.
- Rate limiting particionado por `sub`, no por nombre; en F3 se combina con el tenant.
- **Después del cierre (2026-11-15), en el repaso de F0:** `ValidateOnBuild` en todos los entornos (un registro que
  falta hace fallar el arranque, no el primer request que lo usa) y `ValidateScopes` solo en Development y
  Testing (cuesta en cada resolución). El nombre `Testing` vive en `AppEnvironments`, compartido con las pruebas.
  ADR-018 (`traceresponse`). Hallazgo: el `traceId` del ProblemDetails lo pone .NET; nuestro hook solo cambia el
  `type`. 20 pruebas.

### F0.5 — Casos de uso del producto
**Cierre: 2026-11-14.** Sin código. `docs/casos-de-uso.md` aprobado: 16 decisiones de producto, matriz de actores y
permisos, 11 casos de uso con criterios *Dado / Cuando / Entonces*, 29 reglas (RN-01 a RN-29) con su origen, y 6
supuestos confirmados.
Decisiones que más impactan el diseño:
- **Núcleo común para B2B, B2C y negocio simple;** crédito y listas de precios fuera del Bloque 1 (P1b).
- **Máquina de estados lineal** con pago antes de envío: enviar sin cobrar sería crédito (P3).
- **Inventario descontado al crear la orden;** la cancelación devuelve con movimientos de reversa (ledger inmutable).
- **Impuesto por línea con redondeo comercial** (`AwayFromZero`), como CFDI 4.0; precio y tasa congelados en la orden.
- **Permiso por recurso según el estado:** cancelar una orden `Paid` solo TenantAdmin (primer caso de 403 dependiente
  del dato, ADR 7).
- **PlatformAdmin no ve datos de negocio** de los tenants.
- Datos nuevos para F2 que no estaban en el plan: costo y punto de reorden del producto, moneda y tasa de impuesto del
  tenant, subtotal e impuesto por línea y por orden.
- `ProblemTypes`: la base del URI del catálogo vive en código, no en appsettings (es parte del contrato, no del entorno).
- Errores del framework (404, 405, 401, 429) con el `type` del catálogo vía `UseStatusCodePages` + `CustomizeProblemDetails`.
- Seguridad: JWT de `dotnet user-jwts`, fallback policy (autenticado) y política `PlatformAdmin`.
- Rate limiting por usuario con `Retry-After` tomado del lease; health live/ready/startup; timeouts configurables;
  OpenTelemetry con exportación opt-in (perfil `https-telemetry` + dashboard de Aspire); `TimeProvider`.
- Intento de migrar a .NET 11 revertido (ADR 016).
