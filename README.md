# iPad Monitor Services

Dashboard ligero de recursos para PC con Windows 10/11 y control multimedia audiorítmico para **YouTube Music (Brave)**, optimizado especialmente para tablets antiguas como **iPad mini 2 (iOS 12.5.7 Safari)** y navegadores modernos, sin dependencias externas ni pasos de instalación adicionales.

## Características

- **Cero dependencias externas:** Se compila al vuelo con el compilador `csc.exe` incluido de fábrica en Windows (`.NET Framework 4.x`).
- **Telemetría en tiempo real:** Uso de CPU, RAM, GPU NVIDIA (`nvidia-smi`), velocidad de red (Mbps), almacenamiento y procesos principales.
- **Integración con YouTube Music / Brave:** Portada del álbum, control de reproducción y línea de tiempo mediante Windows SMTC, control de volumen maestro (Core Audio) y letras sincronizadas (LRCLIB).
- **Espectrómetro audiorítmico a 20 Hz:** Captura local por WASAPI Loopback transmitida mediante Server-Sent Events (`/api/audio/stream`), con 6 estilos visuales, 7 temas de color y modo concierto a pantalla completa (Vinilo, Galaxia, Vúmetro, Letras y Visual).
- **Tablero libre para iPad (ES5 compatible):** Widgets arrastrables, redimensionables y cerrables con guardado en `localStorage`.

## Inicio rápido

1. Ejecuta `iniciar-monitor.bat` en tu PC con Windows (compila `MonitorServer.cs` automáticamente si aún no existe el ejecutable).
2. En la consola aparecerá la dirección local de tu red privada, por ejemplo:
   `http://192.168.1.50:8080/`
3. Abre esa URL desde Safari en tu iPad conectada a la misma red Wi-Fi o Zona con cobertura inalámbrica móvil de Windows.

## Privacidad y seguridad integradas

- **Solo red local privada (RFC 1918):** El servidor rechaza en capa TCP cualquier conexión que no provenga de `localhost` o de rangos privados (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `169.254.0.0/16`). Nunca abras ni redirijas el puerto `8080` en tu router hacia Internet.
- **Privacidad del equipo por defecto:** No expone el nombre real de tu PC (`Environment.MachineName`) ni las etiquetas personales de tus discos a menos que lo indiques explícitamente.
- **Protección anti-CSRF y Same-Origin:** Sin `Access-Control-Allow-Origin` abierto, con `Content-Security-Policy` estricta y validación `POST` + cabecera `X-Monitor-Client` en todos los endpoints de control (`/api/volume`, `/api/media/cmd`).
- **Bloqueo opcional con PIN:** Si usas una red Wi-Fi compartida, protege el panel definiendo un PIN en memoria (sin guardarlo en código):

```bat
iniciar-monitor.bat --pin TU_PIN_SECRETO
```

O mediante variable de entorno antes de iniciar:

```bat
set MONITOR_PIN=TU_PIN_SECRETO
iniciar-monitor.bat
```

### Opciones adicionales de línea de comandos

| Opción | Descripción |
| --- | --- |
| `--port <puerto>` | Cambia el puerto TCP (por omisión `8080`). |
| `--pin <clave>` | Exige autenticación por PIN con cookie `HttpOnly; SameSite=Strict`. |
| `--no-processes` | Oculta la lista de procesos activos en `/api/metrics`. |
| `--show-hostname` | Muestra el nombre real del equipo en lugar de `Mi PC`. |
| `--show-labels` | Muestra las etiquetas reales de los volúmenes de disco. |

## Estructura del proyecto

- `MonitorServer.cs` — Servidor HTTP nativo en C#, muestreo de hardware, WASAPI Loopback y control SMTC.
- `web/index.html` — Interfaz web compatible con Safari iOS 12 (ES5, SVG inline y Canvas 2D).
- `iniciar-monitor.bat` — Script de compilación limpia (`/debug-`) y arranque.
