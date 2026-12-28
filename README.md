# Raid Alert

Vigila la ventana de **Rob Run** y, cuando sale «¡Tu base está bajo ataque!» / «Your base is under attack!», hace sonar una alarma a todo volumen en tu Android y (opcional) avisa en Discord.

- `PC/`: programa de Windows (C# .NET 8). Solo mira la imagen de la ventana con el lector de texto de Windows; no toca el juego.
- `Android/`: app de alarma. Se conecta con el PC escaneando un código QR.
- `tools/publicar.js`: `npm run publicar "notas"` tras subir la versión en `package.json`.

Los avisos viajan por [ntfy.sh](https://ntfy.sh) en un canal aleatorio y secreto. La configuración (canal y webhook de Discord) está en `%APPDATA%\Raid Alert\config.json`.

Pruebas: `"Raid Alert.exe" --test informe.txt captura.png` y `--circuito informe.txt captura.png ra-<32 hex>`.
