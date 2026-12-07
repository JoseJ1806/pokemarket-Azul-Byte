# pokemarket-Azul-Byte

## Mapa del proyecto

- `src/PokeArena.Api/Program.cs`: punto de entrada de la API, configuración de servicios, seguridad, registro de los módulos y endpoint `GET /api/cards`.
- `src/PokeArena.Api/Models/`: entidades `Card` y `Ability`, compartidas por la búsqueda y las migraciones.
- `src/PokeArena.Api/Modules/`: monolito modular con núcleo hexagonal (ADR-001). Cada módulo tiene sus casos de uso, sus puertos y sus adaptadores:
  - `Catalog/`: módulo Catálogo de Cartas. `Domain/` guarda las reglas y los estados, `Application/` los casos de uso `CreateCardUseCase` y `GetCardUseCase` y el puerto `ICardRepository` (RepositorioCartas), `Infrastructure/` el adaptador `EfCardRepository` y `Http/` los endpoints `POST /api/cards` y `GET /api/cards/{id}`.
  - `Images/`: módulo Imágenes. `ProcessImageUseCase` valida la imagen y genera la versión pequeña con 3 intentos (ADR-002). Sus puertos son `IImageCodec` y `IImageStore` (AlmacenImagenes), implementados con SkiaSharp y el sistema de archivos.
  - `Identity/`: módulo Identidad y Acceso. Configura la validación de JWT, define la política `AdminOnly` y, desde el Sprint 2, el inicio de sesión con Google. `Domain/` tiene la cuenta `PlayerAccount`, `Application/` el caso de uso `SignInWithProviderUseCase` y sus puertos (`IExternalIdentityProvider`, `IPlayerAccountRepository`, `IAccessTokenIssuer`, `IInitialCollectionGranter`), `Infrastructure/` los adaptadores (`GoogleIdentityProvider`, `EfPlayerAccountRepository`, `JwtAccessTokenIssuer`) y `Http/` los endpoints `POST /api/auth/google` y `GET /api/me`.
- `src/PokeArena.Api/Shared/`: manejo de errores con formato único (`DomainError` y `ProblemResults`).
- `src/PokeArena.Api/Data/`: `DbContext` y factoría usada por Entity Framework Core para conectarse a PostgreSQL.
- `src/PokeArena.Api/Migrations/`: cambios versionados del esquema de la base de datos. Los archivos `*.Designer.cs` son generados por EF Core y no se editan manualmente.
- `src/PokeArena.GameEngine/`: motor de juego, sin dependencias de la API, la base de datos ni HTTP. Desde Iniciar partida (US #129) tiene las reglas de la preparación y del inicio de cada turno: `LocationSelector` elige al azar 3 ubicaciones distintas con al menos 2 que permitan jugar cartas, `DeckShuffler` baraja cada deck, `TurnRules` calcula la mano (3 iniciales y 1 robo por turno hasta 7), el cementerio y la energía de cada turno (2 a 7 más la de las ubicaciones), y `MatchTimeline` deduce de la hora la cuenta regresiva de 5 segundos y el turno en curso (6 turnos de 30 segundos). Los números están en `GameRules`.
- `tests/PokeArena.Tests/`: pruebas de integración que levantan la API (seguridad, filtros, contrato JSON, paginación, creación, validación de imágenes, ciclos de evolución y concurrencia) y pruebas unitarias del caso de uso Crear Carta con dobles de prueba.
- `compose.yaml`: inicia PostgreSQL local para desarrollo y pruebas.
- `.gitignore`: evita incluir compilados, cachés y configuraciones locales en Git.

Cada archivo de código incluye comentarios de orientación sobre su responsabilidad
y sus conexiones. Los archivos JSON de configuración no se comentan porque JSON no
admite comentarios válidos; su propósito está explicado aquí y en `compose.yaml`.

## Migraciones

Las migraciones deben conservarse porque representan la evolución de la base de
datos y se aplican en este orden:

1. `20261019180701_InitialCreate`: crea la tabla inicial `cards`.
2. `20261019183024_ExpandCardForSearch`: agrega código, costo, poder, tipo, rareza e información de habilidades.
3. `20261019190000_EnableUnaccent`: habilita la búsqueda de texto sin distinguir tildes en PostgreSQL.
4. `20261021200158_CreateCardMvp`: agrega la llave de idempotencia, la miniatura y la disponibilidad a `cards`, y crea la tabla `abilities` con `HAB-000` (`Sin Habilidad`).
5. `20261021201439_RemoveLegacyCardFields`: elimina los campos antiguos `SetCode` y `CardNumber`.
6. `20261021211949_AddAbilityAffectedType`: agrega el tipo afectado por la habilidad a `abilities` y a `cards`.
7. `20261024232616_CreateLocations`: crea la tabla `locations`.
8. `20261107073901_AddPlayerAccounts`: crea la tabla `player_accounts` con el índice único sobre proveedor e identificador del proveedor (Sprint 2, inicio de sesión).
9. `20261109025046_CreateCollection`: crea las tablas de la colección: `card_copies`, `initial_deliveries`, `cube_movements` y `cube_balances`.
10. `20261123192832_CreateMatches`: crea la tabla `matches`.
11. `20261124002545_AddDecks`: crea las tablas `decks` y `deck_cards`.
12. `20261125170000_CreateMatchSearches`: crea la tabla `match_searches`, la fila de búsqueda de partida.
13. `20261129200000_AddMatchResults`: agrega el resultado de la partida, las estadísticas del jugador y los movimientos de cubos ligados a una partida.
14. `20261130022708_AddMatchSetup`: agrega la preparación de la partida (US #129): las 3 ubicaciones copiadas del catálogo, el orden barajado de cada deck y el inicio del turno 1. Reemplaza la columna `LocationId`.
15. `20261206180000_AddCardSearchIndexes`: agrega los índices de trigramas (`pg_trgm`) para buscar cartas por nombre sin importar las tildes (US 2.1.2).
16. `20261207120000_RemoveMatchCurrentTurnPlayer`: quita la columna `CurrentTurnPlayerId` de `matches`, heredada de la primera versión de Iniciar partida y sin uso.

También debe conservarse `PokeArenaDbContextModelSnapshot.cs`, que Entity Framework
usa para comparar el modelo actual con futuras migraciones. Los archivos
`*.Designer.cs` contienen metadatos necesarios para reconstruir cada migración.
No se deben borrar ni editar manualmente. Solo sería válido reemplazar todas las
migraciones si se va a crear una base nueva y no existe ningún entorno o dato que
deba conservarse.

## Iniciar el proyecto

Requisitos: .NET 10, Docker Desktop y PostgreSQL mediante Docker Compose.

Desde la carpeta raíz del repositorio:

```powershell
docker compose up -d
```

Configure una clave local para validar los JWT. No la incluya en el código fuente:

```powershell
cd src\PokeArena.Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=pokearena;Username=pokearena;Password=local_dev_password"
dotnet user-secrets set "Jwt:SigningKey" "clave-local-de-desarrollo-con-32-caracteres"
dotnet user-secrets set "Cache:Redis:Configuration" "localhost:6379"
dotnet user-secrets set "Partners:Delivery:SigningKey" "clave-b2b-local-con-32-caracteres"
```

Aplique las migraciones:

```powershell
dotnet ef database update `
	--project src\PokeArena.Api\PokeArena.Api.csproj `
	--startup-project src\PokeArena.Api\PokeArena.Api.csproj
```

Inicie la API:

```powershell
dotnet run `
	--project src\PokeArena.Api\PokeArena.Api.csproj `
	--launch-profile http
```

Con el perfil `http`, la API escucha en `http://localhost:5034`. La búsqueda queda disponible en `http://localhost:5034/api/cards` y requiere un
JWT válido con el rol `Admin`. Los jugadores obtienen su JWT iniciando sesión con
Google (ver "Inicio de sesión con Google"). Para administradores en desarrollo,
`src/PokeArena.Web/scripts/generar-token.mjs` firma un token con la misma clave.
Desde el Sprint 2 todo token debe traer el emisor `pokearena` y la audiencia
`pokearena-api` (configurados en `appsettings.json`), o la API responde 401.

Para comprobar la solución y ejecutar las pruebas:

```powershell
dotnet build PokeArena.slnx
dotnet test PokeArena.slnx
```

Las pruebas de integración utilizan una base separada llamada `pokearena_tests`.
No ejecutan limpieza ni recreación sobre la base de desarrollo `pokearena`.

## Buscar cartas

`GET /api/cards` requiere un JWT cuyo rol sea `Admin`. Configure `Jwt:SigningKey`
mediante secretos de desarrollo o variables de entorno; la aplicación no incluye
credenciales ni tokens predeterminados. Los parámetros `q`, `code`, `cost`,
`minCost`, `maxCost`, `power`, `minPower`, `maxPower`, `type`, `rarity`,
`abilityCode`, `abilityTrigger` y `abilityEffect` se combinan con lógica AND.

La respuesta tiene un máximo de 100 cartas. La primera petición devuelve
`nextCursor` cuando hay más resultados; envíe ese valor como `cursor` en la
siguiente petición. El cursor fija el mayor `Id` visible al iniciar el recorrido,
por lo que las cartas creadas después quedan fuera de ese recorrido y aparecen en
una búsqueda nueva. No combine `cursor` con `page`.

La búsqueda textual ignora mayúsculas y tildes, escapa `%`, `_` y `\\`, y usa la
extensión PostgreSQL `unaccent`. Aplique las migraciones antes de usar el endpoint.
El repositorio todavía no contiene un catálogo oficial centralizado de tipos ni
rareza; por eso esos filtros se comparan contra los valores persistidos y queda
pendiente definir y validar ese catálogo cuando producto lo publique.

Ejemplos:

```http
GET /api/cards?q=dragon&pageSize=20
Authorization: Bearer <jwt-admin>

GET /api/cards?type=Agua&rarity=Rara&minCost=2&maxCost=5&abilityCode=AB-01
Authorization: Bearer <jwt-admin>

GET /api/cards?pageSize=20&cursor=<nextCursor>
Authorization: Bearer <jwt-admin>
```

## Inicio de sesión con Google

Un jugador inicia sesión con su cuenta de Google y recibe una credencial propia de
PokéArena (un JWT de 15 minutos). Desde ahí, todas las solicitudes usan esa
credencial y no el token de Google (RNF-SEG-01). El flujo completo está en el
diagrama de secuencia de la wiki V5.

1. El navegador muestra el botón de Google (`IniciarSesion.vue`) y recibe un ID token.
2. Lo envía a `POST /api/auth/google` con el cuerpo `{ "idToken": "..." }`.
3. La API valida firma, emisor, audiencia y expiración con las claves públicas de Google.
4. Busca la cuenta por proveedor e identificador de Google (no por correo). Si no
   existe, la crea con rol `Player` y Elo 0. Dos ingresos simultáneos de una persona
   nueva crean una sola cuenta gracias al índice único de `player_accounts`.
5. Pide la colección inicial al módulo de colección (por ahora no hace nada).
6. Responde 200 con accessToken, expiresAt, player, isNewAccount e initialCollection.

Errores: 400 si falta `idToken`, 401 si el token de Google no es válido y 503 si
Google no responde o si falta configurar el Client ID. Todos usan
`application/problem+json` con el campo `code`.

`GET /api/me` devuelve la cuenta dueña del token. No recibe Id en la ruta, así que
no se pueden pedir datos de otro jugador (RNF-SEG-04).

### Configurar el Client ID de Google

El Client ID se obtiene en Google Cloud Console (credencial OAuth de tipo
"Aplicación web" con los orígenes autorizados `http://localhost:5173` y
`http://localhost`). No es secreto. Se configura en dos lugares con el mismo valor:

```powershell
# API (secretos de usuario, desde src\PokeArena.Api)
dotnet user-secrets set "Authentication:Google:ClientId" "<client-id>"
```

```text
# Frontend: copiar src/PokeArena.Web/.env.example como .env.local y completar
VITE_GOOGLE_CLIENT_ID=<client-id>
```

Paso a paso para configurarlo en cada equipo, con solución de errores comunes:
[docs/configurar-inicio-sesion-google.md](docs/configurar-inicio-sesion-google.md).

Sin Client ID la API arranca igual y el inicio de sesión responde 503 explicando
qué falta. Las pruebas automáticas no lo necesitan, porque reemplazan a Google por
un proveedor falso.

## Cómo se crea una carta

Para crear una carta, un administrador envía sus datos y una imagen a
`POST /api/cards`. La API hace todo el proceso en una sola solicitud:

1. Comprueba que los datos estén completos y sean válidos.
2. Busca la habilidad seleccionada. Si la carta no tiene habilidad, se debe usar
   `HAB-000` (`Sin Habilidad`).
3. Genera automáticamente un código para la carta, por ejemplo `PKA-AGU-001`.
4. Valida la imagen y genera una miniatura de 200 x 280 píxeles, con hasta 3
   intentos dentro de la misma solicitud.
5. Guarda las imágenes y la carta. La carta queda disponible solo si la miniatura
   se generó (estado de imagen `Lista`). Si fallaron los 3 intentos, se guarda con
   estado `Fallida` y no disponible, y el administrador lo ve en la respuesta. Si
   falla el guardado en la base de datos, se borran los archivos.

La petición debe usar `multipart/form-data`, incluir un encabezado
`Idempotency-Key` único y contener estos campos:

| Campo         | Qué representa                                               |
| ------------- | ------------------------------------------------------------ |
| `Name`        | Nombre de la carta                                           |
| `Cost`        | Costo, entre 0 y 10                                          |
| `Power`       | Poder, entre -20 y 20                                        |
| `Type`        | `Fuego`, `Agua`, `Planta`, `Eléctrico`, `Psíquico` o `Lucha` |
| `Rarity`      | `Común`, `Poco común`, `Rara` o `Legendaria`                 |
| `AbilityCode` | Código de una habilidad existente                            |
| `Image`       | Imagen PNG, JPG o WebP                                       |

La imagen no puede superar 5 MB, debe tener formato vertical 5:7 y una
resolución mínima de 600 x 840 píxeles. Las habilidades disponibles se pueden
consultar con `GET /api/abilities`.

Ejemplo con PowerShell:

```powershell
$form = @{
    Name = "Charizard"
    Cost = 5
    Power = 18
    Type = "Fuego"
    Rarity = "Rara"
    AbilityCode = "HAB-000"
    Image = Get-Item ".\charizard.png"
}

Invoke-RestMethod `
    -Uri "http://localhost:5034/api/cards" `
    -Method Post `
    -Headers @{
        Authorization = "Bearer <jwt-admin>"
        "Idempotency-Key" = [guid]::NewGuid().ToString()
    } `
    -Form $form
```

Si se repite la misma solicitud con el mismo `Idempotency-Key`, la API devuelve
la carta existente en lugar de crear una segunda (200 en lugar de 201). Si la misma
llave se usa con datos distintos (nombre, costo, poder, tipo, rareza o habilidad),
la API responde 409 con `code` `idempotency-key-conflict`. La imagen no se compara
entre solicitudes. Si algún dato o la imagen no es válido, la API responde 400 con un
error en formato `application/problem+json`, con los campos `code` y `field`, y la
carta no se guarda.

Los códigos se generan por tipo con el formato `PKA-<TIPO>-<NNN>`. Para calcular el
siguiente, la API consulta solo el código más alto del tipo, y los bloqueos de
PostgreSQL (advisory locks) evitan duplicados cuando dos administradores crean
cartas del mismo tipo al mismo tiempo.

## Cómo se crea una ubicación

Un administrador envía `POST /api/locations` con `multipart/form-data` y el
encabezado `Idempotency-Key`. Campos: `Name`, `Description`, `CardLimit` (0 a 5),
`EnergyMode` (`Fija` con `EnergyAmount` de 0 a 3, o `PorCartas` con `EnergyAmount`
de 0 a 2), `EffectType` y `EffectParameters` (opcionales) e `Image`.

La imagen debe ser horizontal 4:3, PNG, JPG o WebP, de máximo 5 MB y mínimo
800 x 600. Se genera una versión pequeña de 320 x 240, con hasta 3 intentos
(ADR-002). Tipos de efecto y parámetros:

| `EffectType`          | `EffectParameters`                                                 |
| --------------------- | ------------------------------------------------------------------ |
| `BonificacionPorTipo` | `{"tipo":"Fuego","cantidad":3}` (cantidad de -5 a 5)               |
| `ModificadorDeCosto`  | `{"cantidad":-2,"tipoAfectado":"Agua"}` (tipoAfectado es opcional) |
| `RestriccionPorTurno` | `{"turnos":[1,2]}` (turnos del 1 al 6, sin repetir)                |

Responde 201 al crear y 200 si la misma `Idempotency-Key` ya la había creado. Los
errores usan `application/problem+json` con `code` y `field`.

## Ficha de una carta

`GET /api/cards/{id}` requiere un JWT con rol `Admin` y devuelve la carta con el
detalle de su habilidad en el objeto `ability` (código, nombre, evento, efecto, tipo
afectado, si es de evolución y la carta destino). Si la carta no tiene habilidad,
`ability` es `null`. Muestra también las cartas con imagen `Pendiente` o `Fallida`, para
que el administrador pueda ver el estado de la imagen. Si el id no existe, responde
404 con `code` `card-not-found`.
