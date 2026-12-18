# iPad & Android PC Monitor Services

Dashboard ligero de recursos para PC con Windows 10/11 y visualizador multimedia audiorítmico para **YouTube Music (Brave)**, compatible tanto con **teléfonos y tablets Android** (PWA a pantalla completa, 60 FPS, *Screen Wake Lock*) como con tablets antiguas como **iPad mini 2 (iOS 12.5.7 Safari)**, sin dependencias externas.

## Características

- **Cero dependencias externas:** Se compila al vuelo con el compilador `csc.exe` incluido de fábrica en Windows (`.NET Framework 4.x`).
- **Telemetría en tiempo real:** Uso de CPU, RAM, GPU NVIDIA (`nvidia-smi`), velocidad de red (Mbps), almacenamiento y procesos principales.
- **Integración con YouTube Music / Brave:** Portada del álbum, extracción automática de paleta de colores en vivo, control de reproducción circular y línea de tiempo mediante Windows SMTC, control de volumen maestro (Core Audio) y letras tipo karaoke sincronizadas (LRCLIB).
- **Espectrómetro y visualizador audiorítmico:** Captura local por WASAPI Loopback transmitida mediante Server-Sent Events (`/api/audio/stream`) hasta a **35 Hz / 60 FPS**:
  - **12 modos de visualización (+ `OFF`):** `LED`, `Pilares`, `Espejo`, `Ondas`, `Montañas`, `Radial`, `ADN`, `Órbita`, `Plasma`, `Matriz`, `Láser` y `Prisma`.
  - **7 escenas a pantalla completa:** `Vinilo`, `Galaxia`, `Vúmetro`, `Letras`, `Visual`, `Túnel` (3D) y `Esfera` (3D).
  - **14 temas de color:** Incluyendo `Portada` (dinámico) y `Arcoíris` (camaleón al ritmo del pulso), con HUD táctil grande y **auto-ocultado automático** tras `4.5 s` de inactividad.
- **Diseño adaptable multi-dispositivo:**
  - **Android (teléfonos y tablets, vertical y horizontal):** PWA instalable a pantalla completa (`manifest.webmanifest` + `sw.js`), API `Screen Wake Lock` para mantener la pantalla encendida, pantalla completa inmersiva automática, soporte para el gesto/botón **Atrás** de Android y layouts independientes al rotar el teléfono.
  - **iPad (Safari iOS 12+):** Motor ES5 puro sin dependencias modernas, modo web app (`Add to Home Screen`) y `Modo Eco` para máximo ahorro de batería.

## Inicio rápido

### En Android (Wi-Fi, Anclaje USB o Cable USB ADB a 60 FPS)

1. **Por Wi-Fi / Hotspot local:**
   - Ejecuta `iniciar-monitor.bat` en tu PC.
   - Abre en **Chrome, Brave o Edge** de tu Android la dirección LAN o Hotspot mostrada en consola (ej. `http://192.168.1.50:8080/` o `http://192.168.137.1:8080/`).
   - *(Opcional)* Toca el menú del navegador (`⋮`) → **Instalar aplicación / Agregar a la pantalla principal** para abrirlo como app nativa sin barras del navegador.
2. **Por cable USB con Anclaje de red USB (sin ADB):**
   - Conecta tu Android por USB y activa **Compartir conexión por USB** (*Anclaje a red USB / RNDIS*) en los ajustes del teléfono.
   - La consola detectará automáticamente la interfaz USB (`192.168.42.x`) y mostrará la URL directa por cable.
3. **Por cable USB directo a 60 FPS vía ADB (`http://127.0.0.1:8080/`):**
   - Con la *Depuración USB* activa en tu Android y `adb.exe` disponible en el sistema, ejecuta **`conectar-android-usb.bat`** (o presiona la tecla **`[A]`** en la consola de `MonitorServer`).
   - Se creará automáticamente el túnel `adb reverse tcp:8080 tcp:8080` y se abrirá `http://127.0.0.1:8080/` en tu Android con **60 FPS reales, audio a 35 Hz, PWA y pantalla siempre encendida (*Wake Lock*)** sin consumir Wi-Fi ni datos móviles.

### En iPad (Safari iOS 12+ o Spacedesk)

1. Ejecuta `iniciar-monitor.bat` en tu PC con Windows.
2. Abre la URL mostrada en **Safari** de tu iPad y usa **Compartir → Añadir a pantalla de inicio**.
3. Con **`Eco: ON`** activo, el renderizado cae a `0 FPS` y cero tráfico SSE cuando la música está en pausa para ahorrar hasta ~70 % de energía en el chip Apple A7.

## Privacidad y seguridad integradas

- **Solo red local privada (RFC 1918 / Loopback):** El servidor rechaza en capa TCP cualquier conexión que no provenga de `localhost` o de rangos privados (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `169.254.0.0/16`).
- **Privacidad del equipo por defecto:** No expone el nombre real de tu PC ni las etiquetas personales de tus discos a menos que lo indiques explícitamente.
- **Protección anti-CSRF y Same-Origin:** Validación `POST` + cabecera `X-Monitor-Client` y `Content-Security-Policy` estricta.
- **Bloqueo opcional con PIN:**

```bat
iniciar-monitor.bat --pin TU_PIN_SECRETO
```

### Opciones de línea de comandos

| Opción | Descripción |
| --- | --- |
| `--port <puerto>` | Cambia el puerto TCP (por omisión `8080`). |
| `--android-usb` | Activa el detector automático de túnel USB por ADB (`127.0.0.1`) para Android. |
| `--no-auto-usb` | Desactiva la apertura automática en pantallas secundarias virtuales (Spacedesk). |
| `--pin <clave>` | Exige autenticación por PIN con cookie `HttpOnly; SameSite=Strict`. |
| `--no-processes` | Oculta la lista de procesos activos en `/api/metrics`. |
| `--show-hostname` | Muestra el nombre real del equipo en lugar de `Mi PC`. |
| `--show-labels` | Muestra las etiquetas reales de los volúmenes de disco. |

## Estructura del proyecto

- `MonitorServer.cs` — Servidor HTTP nativo en C#, telemetría Win32/NVIDIA, WASAPI Loopback, control SMTC y puente USB/ADB.
- `web/index.html` — Interfaz web y visualizador adaptable para Android e iPad (compatible desde iOS 12 ES5 hasta Android Chrome moderno).
- `web/manifest.webmanifest`, `web/icon.svg`, `web/sw.js` — Soporte PWA instalable a pantalla completa en Android.
- `iniciar-monitor.bat` — Script de compilación limpia y arranque general.
- `conectar-android-usb.bat` — Script de arranque con túnel USB ADB automático para Android.
