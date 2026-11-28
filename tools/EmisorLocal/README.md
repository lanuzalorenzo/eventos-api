# Emisor local

Emisor OIDC para el stack local de eventos. No es Entra ID ni un emulador de
Entra: es un servidor OpenIddict que emite tokens `client_credentials` con
firma RS256, discovery y JWKS, para que la API y el consumidor funcionen sin
salir de la red de Docker.

Solo para el entorno local. Escucha en la red interna del compose; no se
publica en el host y no se usa en Azure.

## Configuración

| Clave | Por defecto | Qué hace |
|---|---|---|
| `Emisor:Issuer` | `http://emisor:8080/` | Identificador que valida la API |
| `Emisor:Audiencia` | `eventos-api` | `aud` del token |
| `Emisor:ClienteId` | `cliente-local` | Cliente de `client_credentials` |
| `Emisor:ClienteSecreto` | obligatorio | Secreto del cliente; se pasa por entorno |
| `Emisor:Rol` | `eventos.consumir` | Claim `roles` del token |
| `Emisor:Claves` | `/app/keys` | Volumen con los PFX de firma y cifrado |
| `Emisor:ClaveContrasena` | obligatorio | Contraseña de los PFX; se pasa por entorno |
| `ConnectionStrings:Emisor` | `Data Source=/app/data/emisor.db` | SQLite con clientes y scopes |

El primer arranque crea el esquema SQLite, el cliente y el scope `eventos`, y
genera los dos PFX si faltan. La clave de firma sobrevive al reinicio mientras
el volumen de `/app/keys` se conserve. Cambiar `Emisor:ClienteSecreto` se aplica
al reiniciar; cambiar `Emisor:ClaveContrasena` exige borrar antes el volumen de
`/app/keys`, porque el PFX anterior no se abre con la contraseña nueva.

## Prueba

```bash
curl -s http://localhost:8081/.well-known/openid-configuration
curl -s -X POST http://localhost:8081/connect/token \
  -d grant_type=client_credentials \
  -d client_id=cliente-local \
  -d client_secret="$EMISOR_CLIENTE_SECRETO" \
  -d scope=eventos
```

El `access_token` es un JWT firmado; su payload lleva `aud: eventos-api`,
`scope: eventos` y `roles: eventos.consumir`.

## Docker

```bash
docker build -f tools/EmisorLocal/Dockerfile -t emisor-local .
docker run --rm -p 127.0.0.1:8081:8080 \
  -e ASPNETCORE_ENVIRONMENT=Development \
  -e Emisor__Issuer=http://localhost:8081/ \
  -e Emisor__ClienteSecreto="$EMISOR_CLIENTE_SECRETO" \
  -e Emisor__ClaveContrasena="$EMISOR_CLAVE_CONTRASENA" \
  -v emisor-datos:/app/data -v emisor-claves:/app/keys emisor-local
```

El puerto se publica solo en `127.0.0.1` para probarlo desde el host; en el
compose completo no se publica y solo lo ven la API y el consumidor.
