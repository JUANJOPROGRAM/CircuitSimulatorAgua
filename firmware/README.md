# Firmware del prototipo (escenario A, vivienda, escala de laboratorio)

Usa las mismas ecuaciones, pines y parámetros que el simulador de escritorio (`Preajustes.Laboratorio`).

- `arduino_uno/arduino_uno.ino`: control local (mide, filtra, volumen, alarmas, bomba, buzzer, LCD, CSV por serie).
- `esp32/esp32.ino`: pasarela Wi-Fi/MQTT + baseline (ec. 5) + predicción ML (ec. 6) con regresión lineal.
- `esp32/coeficientes.h`: **copia** de `modelo/export/coeficientes_arduino.h`; si se reentrena el modelo, volver a copiarla.

Cada bloque lógico empieza con `// @seccion <Título> :: <explicación sencilla>` (la app de escritorio lo lee).

## Conexiones del Arduino UNO R3

| Componente | Señal | Pin Arduino | Nota |
|---|---|---|---|
| JSN-SR04T | TRIG | D9 | alimentación 5 V |
| JSN-SR04T | ECHO | D10 | |
| DS18B20 | DATA | D2 | resistencia de 4,7 kOhm entre DATA y 5 V |
| Módulo relé | IN | D7 | **activo en BAJO** (LOW = bomba ON, HIGH = OFF) |
| Buzzer (pasivo) | señal | D8 | se maneja con `tone()` |
| LED verde | ánodo | D3 | resistencia 220 Ohm en serie |
| LED ámbar | ánodo | D5 | resistencia 220 Ohm en serie |
| LED rojo | ánodo | D6 | resistencia 220 Ohm en serie |
| LCD 16x2 I2C | SDA | A4 | dirección 0x27 |
| LCD 16x2 I2C | SCL | A5 | |
| ESP32 | RX2 (GPIO16) | TX (D1) | divisor: D1 - 1 kOhm - GPIO16 - 2 kOhm - GND (5 V a ~3,3 V) |
| ESP32 | TX2 (GPIO17) | RX (D0) | directo; devuelve la predicción para el LCD |

Todos los GND en común. **Desconectar los cables de D0 y D1 al cargar el sketch por USB**: comparten línea con el USB y la carga falla.

## Datos que envía el Arduino (CSV, 9600 baudios, cada 10 s)

`timestamp(ms),distancia(m),temperatura(C),nivel(m),volumen(L),caudal_neto(L/min),bomba(0/1),estado_alarma`

Las líneas que empiezan con `#` son avisos y se ignoran. Si la lectura no es válida, distancia, nivel, volumen y caudal van vacíos y el estado es `SIN_LECTURA`.

## Datos que devuelve el ESP32 (para el LCD)

`T,<horas>`: horas hasta quedarse sin agua; `-1` = sin predicción, `9999` = más de 30 días. El LCD muestra arriba los litros y el estado, y abajo «Acaba en 1d 11h». Si pasa 1 minuto sin noticias, muestra «Sin prediccion». El ESP32 usa la regresión lineal y no aprende el gasto de cada casa como la app, así que su estimación puede diferir.

## Tópicos MQTT (ESP32)

Base `cajamarca/vivienda01/tanque/`: `nivel` (m), `volumen` (L), `caudal_neto` (L/min), `alarma`, `bomba`, `temperatura`, `t_baseline` (h), `t_ml` (h). Los tiempos valen `-1` si no se pueden calcular o el tanque no se vacía en 168 h. SSID, clave y broker son de ejemplo: completarlos en `esp32.ino`.

## Bibliotecas (Gestor de bibliotecas del Arduino IDE)

- Arduino UNO: `OneWire`, `DallasTemperature`, `LiquidCrystal I2C` (la que define `LiquidCrystal_I2C`, p. ej. de Frank de Brabander); `Wire` ya viene incluida.
- ESP32: `PubSubClient` (Nick O'Leary) y el paquete de placas "esp32" de Espressif (incluye WiFi).

## Cómo probar

1. **Arduino**: Arduino IDE, placa "Arduino UNO", abrir `arduino_uno/arduino_uno.ino`, cargar y abrir el Monitor Serie a 9600.
2. **Tinkercad Circuits**: soporta el UNO, pero **no tiene ESP32**, y probablemente no tiene JSN-SR04T ni DS18B20 (verificar en el editor; sustituir por HC-SR04 y TMP36 exige adaptar la lectura de temperatura). Sirve para el lado del Arduino; el ESP32 y MQTT no se simulan allí.
3. **Wokwi**: soporta Arduino UNO y ESP32 (con HC-SR04, DS18B20, LCD I2C, relé, buzzer, LEDs); permite conectar ambas placas por serie y probar toda la cadena con un broker MQTT público de pruebas.
4. **ESP32**: placa "ESP32 Dev Module", completar red y broker, cargar y revisar los tópicos con `mosquitto_sub -t "cajamarca/vivienda01/tanque/#" -v`.
