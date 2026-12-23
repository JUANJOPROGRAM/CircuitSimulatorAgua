/*
 * ESP32 DevKit - Pasarela Wi-Fi/MQTT y predicción del tiempo hasta el vaciado
 * Proyecto: Sistema inteligente para monitorear y predecir la reserva de agua (Cajamarca)
 *
 * Qué hace: recibe por Serial2 (GPIO16) las líneas CSV que envía el Arduino UNO, las publica por MQTT y calcula
 * el tiempo hasta el vaciado de dos formas: el método de referencia (baseline, ec. 5) y el modelo de ML (ec. 6).
 *
 * LIMITACIÓN: la app de escritorio usa el Random Forest (mejor modelo); aquí se usa la REGRESIÓN LINEAL,
 * cuyos coeficientes (coeficientes.h, copia de modelo/export/coeficientes_arduino.h) caben en memoria.
 * Si se reentrena el modelo, hay que volver a copiar ese archivo.
 *
 * Bibliotecas: WiFi (incluida con el núcleo ESP32), PubSubClient.
 */
#include <WiFi.h>
#include <PubSubClient.h>
#include <time.h>
#include <math.h>
#include "coeficientes.h"

// @seccion Parámetros y datos de conexión :: Aquí se escriben la red Wi-Fi, el servidor MQTT y las medidas del tanque (las mismas que en el Arduino). Los datos de red son de ejemplo: hay que poner los reales antes de usar.
// --- Red (EJEMPLO: no hay datos reales; completar antes de cargar) ---
const char* WIFI_SSID     = "TU_RED_WIFI";
const char* WIFI_CLAVE    = "TU_CLAVE";
const char* MQTT_SERVIDOR = "192.168.0.10";   // IP del broker Eclipse Mosquitto
const uint16_t MQTT_PUERTO = 1883;
const char* MQTT_USUARIO  = "";               // vacío = sin autenticación
const char* MQTT_CLAVE    = "";
const char* MQTT_ID       = "esp32-vivienda01";
const char* TOPICO_BASE   = "cajamarca/vivienda01/tanque/";

// --- Tanque (mismos valores que Preajustes.Laboratorio y que el Arduino) ---
const bool  TANQUE_CILINDRICO = true;
const float RADIO_M = 0.15f, LARGO_M = 0.30f, ANCHO_M = 0.24f;
const float H_MAX_M = 0.38f;                  // se usa para el volumen útil
const float V_MIN_FRACCION = 0.10f;           // V_min = 10 % del volumen útil
const float CAUDAL_BOMBA_LH = 120.0f;         // caudal de la minibomba [L/h]
const float CAPACIDAD_REFERENCIA_L = 997.455668f; // tanque con el que se entrenó el modelo (modelo_consumo.json)

// --- Horario de abastecimiento (agua de la red): [inicio, fin) en horas, todos los días ---
const float HORA_ABAST_INICIO = 5.0f;
const float HORA_ABAST_FIN    = 10.0f;

// --- Hora real: Perú = UTC-5, sin horario de verano ---
const long ZONA_HORARIA_S = -5L * 3600L;
const char* SERVIDOR_NTP  = "pool.ntp.org";

// --- Predicción ---
const int HORIZONTE_H = 168;                  // se simula hasta 7 días
const int HORIZONTE_SIN_RED_H = 720;          // autonomía si no llega más agua: hasta 30 días
const int VENTANA_H   = 24;                   // ventana móvil de consumo (baseline y lag24)

// @seccion Conexión con el Arduino :: El ESP32 escucha por el pin GPIO16 (RX2) lo que el Arduino envía por su pin TX. Entre ambos va un divisor de tensión de 1 kΩ y 2 kΩ porque el Arduino trabaja a 5 V y el ESP32 a 3,3 V.
const uint8_t PIN_RX2 = 16;                   // recibe del TX (D1) del Arduino
const uint8_t PIN_TX2 = 17;                   // envía la predicción al RX (D0) del Arduino, para el LCD
const unsigned long VELOCIDAD_SERIE = 9600UL;

WiFiClient clienteWifi;
PubSubClient mqtt(clienteWifi);
char lineaSerie[160];
uint8_t nSerie = 0;

// @seccion Wi-Fi, hora y MQTT :: El ESP32 se conecta a la red, pide la hora a internet (NTP, hora de Perú) y se conecta al servidor MQTT. Si se cae la conexión, la reintenta sin detenerse.
void conectarWifi() {
  if (WiFi.status() == WL_CONNECTED) return;
  static unsigned long ultimoIntento = 0;
  if (millis() - ultimoIntento < 10000UL && ultimoIntento != 0) return;
  ultimoIntento = millis();
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_CLAVE);
}

void conectarMqtt() {
  if (WiFi.status() != WL_CONNECTED || mqtt.connected()) return;
  static unsigned long ultimoIntento = 0;
  if (millis() - ultimoIntento < 5000UL && ultimoIntento != 0) return;
  ultimoIntento = millis();
  if (strlen(MQTT_USUARIO) > 0) mqtt.connect(MQTT_ID, MQTT_USUARIO, MQTT_CLAVE);
  else mqtt.connect(MQTT_ID);
}

// Devuelve true si la hora ya se sincronizó; llena 'ahora' con la hora local de Perú.
bool horaLocal(struct tm &ahora) {
  time_t t = time(nullptr);
  if (t < 1700000000L) return false;          // aún sin sincronizar con NTP
  localtime_r(&t, &ahora);
  return true;
}

// @seccion Leer la línea del Arduino :: Cada medición llega como una línea de texto con campos separados por comas. Aquí se arma la línea carácter por carácter y se separa en nivel, volumen, caudal, bomba y estado.
struct Medicion {
  bool valida;          // false si la lectura no fue válida (campos vacíos)
  float distancia, temperatura, nivel, volumen, caudal;
  bool bomba;
  char alarma[16];
};

float campoFloat(const char* s) {
  return (s == nullptr || s[0] == '\0') ? NAN : (float)atof(s);
}

// Separa "ts,distancia,temp,nivel,vol,caudal,bomba,alarma". Las líneas con '#' son avisos y se ignoran.
bool interpretarLinea(char* linea, Medicion &m) {
  if (linea[0] == '#' || linea[0] == '\0') return false;
  char* campos[8];
  int n = 0;
  char* p = linea;
  campos[n++] = p;
  while (*p && n < 8) {
    if (*p == ',') { *p = '\0'; campos[n++] = p + 1; }
    p++;
  }
  if (n < 8) return false;
  m.distancia = campoFloat(campos[1]);
  m.temperatura = campoFloat(campos[2]);
  m.nivel = campoFloat(campos[3]);
  m.volumen = campoFloat(campos[4]);
  m.caudal = campoFloat(campos[5]);
  m.bomba = atoi(campos[6]) == 1;
  strncpy(m.alarma, campos[7], sizeof(m.alarma) - 1);
  m.alarma[sizeof(m.alarma) - 1] = '\0';
  m.valida = !isnan(m.volumen) && !isnan(m.nivel);
  return true;
}

// @seccion Publicar por MQTT :: Cada dato se envía a su propio tópico, por ejemplo cajamarca/vivienda01/tanque/volumen. Así el panel (Node-RED o Grafana) puede leerlos por separado. Si el tiempo no está disponible se publica -1.
void publicar(const char* subtopico, const char* valor) {
  if (!mqtt.connected()) return;
  char topico[96];
  snprintf(topico, sizeof(topico), "%s%s", TOPICO_BASE, subtopico);
  mqtt.publish(topico, valor);
}

void publicarNumero(const char* subtopico, float valor, int decimales) {
  char buf[24];
  snprintf(buf, sizeof(buf), "%.*f", decimales, valor);
  publicar(subtopico, buf);
}

// @seccion Consumo por hora :: Con los datos de cada hora se calcula cuánta agua se consumió: lo que entró por la bomba menos lo que cambió el volumen del tanque. Este historial de 24 horas alimenta al baseline y al modelo.
// Historial de consumo [L/h]: histor[VENTANA_H-1] es la última hora completa. Si faltan horas, lo no usado es 0.
float historial[VENTANA_H];
int nHistorial = 0;
long horaEnCurso = -1;            // hora (epoch/3600) que se está acumulando
float vInicioHora = NAN;          // volumen medido al empezar la hora [L]
float ingresoHoraL = 0;           // agua que entró por la bomba en la hora [L]
bool horaParcial = true;          // la primera hora tras encender está incompleta
unsigned long tMedicionPrevia = 0;

void agregarHistorial(float consumoLh) {
  if (nHistorial < VENTANA_H) {
    historial[nHistorial++] = consumoLh;
  } else {
    for (int i = 0; i < VENTANA_H - 1; i++) historial[i] = historial[i + 1];
    historial[VENTANA_H - 1] = consumoLh;
  }
}

// lagN = valor de hace N horas (1 = última hora completa); 0 si todavía no hay datos.
float lag(const float* h, int n, int k) {
  return n >= k ? h[n - k] : 0.0f;
}

// Actualiza el acumulado de la hora con cada medición y cierra la hora cuando cambia.
void acumularConsumo(const Medicion &m, unsigned long ahoraMs) {
  time_t t = time(nullptr);
  if (t < 1700000000L) return;
  long hora = (long)(t / 3600);   // horas desde 1970 (UTC); el cambio de hora coincide con el de Perú
  float dtH = tMedicionPrevia ? (float)(ahoraMs - tMedicionPrevia) / 3600000.0f : 0.0f;
  tMedicionPrevia = ahoraMs;
  if (horaEnCurso < 0) horaEnCurso = hora;
  if (hora != horaEnCurso) {
    // Cerrar la hora: consumo = max(0, ingreso - variación de volumen), como el simulador.
    float c = nHistorial > 0 ? historial[nHistorial - 1] : 0.0f;
    if (!horaParcial && !isnan(vInicioHora) && m.valida) c = fmaxf(0.0f, ingresoHoraL - (m.volumen - vInicioHora));
    agregarHistorial(c);
    horaEnCurso = hora;
    vInicioHora = m.valida ? m.volumen : NAN;
    ingresoHoraL = 0;
    horaParcial = false;
  }
  if (isnan(vInicioHora) && m.valida) vInicioHora = m.volumen;
  if (m.bomba) ingresoHoraL += CAUDAL_BOMBA_LH * dtH;   // ingreso estimado con el caudal nominal y el relé
}

// @seccion Baseline: tiempo de referencia :: Método simple: se divide el agua útil que queda entre el consumo medio de las últimas 24 horas. Sirve de comparación para saber si el modelo de ML realmente mejora.
float areaBase() {
  return TANQUE_CILINDRICO ? PI * RADIO_M * RADIO_M : LARGO_M * ANCHO_M;
}
float volumenUtil() {
  return areaBase() * H_MAX_M * 1000.0f;
}
float volumenMinimo() {
  return V_MIN_FRACCION * volumenUtil();
}

// Ec. (5): t_ref = (V_actual - V_min) / q_media  [h]; q_media = media de la ventana móvil de 24 h. Devuelve -1 si no se puede calcular.
float tiempoBaseline(float vActual) {
  if (nHistorial == 0) return -1.0f;
  int n = nHistorial < VENTANA_H ? nHistorial : VENTANA_H;
  float suma = 0;
  for (int i = nHistorial - n; i < nHistorial; i++) suma += historial[i];
  float q = suma / n;
  if (q <= 0) return -1.0f;
  return fmaxf(0.0f, vActual - volumenMinimo()) / q;
}

// @seccion Modelo de ML: regresión lineal :: Con 10 datos (hora, día, consumos de las horas anteriores, volumen y si hay agua de la red) el modelo estima cuánta agua se consumirá en la hora siguiente. Los coeficientes vienen de entrenar el modelo en Python.
const int NUM_VARIABLES = 10;
// Orden: hora_sin, hora_cos, dia_semana (lunes=0), fin_semana, lag1, lag2, lag3, lag24, volumen, abastecimiento

// true si a esa hora hay agua de la red (ventana [inicio, fin) todos los días)
bool hayAbastecimiento(int hora) {
  return hora >= HORA_ABAST_INICIO && hora < HORA_ABAST_FIN;
}

// Predice el consumo de la hora siguiente [L/h] en la escala del modelo (nunca negativo).
float predecirConsumo(const float* x) {
  float y = intercepto_lineal;
  for (int i = 0; i < NUM_VARIABLES; i++) y += coef_lineal[i] * x[i];
  return fmaxf(0.0f, y);
}

// @seccion Predicción: tiempo hasta el vaciado :: Se simula hora a hora hacia el futuro: en cada hora el modelo estima el consumo y, si hay horario de abastecimiento, entra agua de la bomba. El tiempo al vaciado es la primera hora en que el volumen llega al mínimo.
// Ec. (6): t_ML = min{k : suma(q_i - e_i) >= V_actual - V_min}. Devuelve horas, o -1 si no se vacía en el horizonte (o sin hora NTP).
// Igual que Prediccion.cs: el volumen se limita a la capacidad y el modelo trabaja en su escala de referencia.
// Con conRed = false se supone que no llega más agua (e = 0): es la autonomía que se muestra si el tanque no llega a vaciarse.
float tiempoML(float vActual, bool conRed, int horizonte) {
  struct tm ahora;
  if (!horaLocal(ahora)) return -1.0f;
  float vMin = volumenMinimo();
  if (vActual <= vMin) return 0.0f;
  float cap = volumenUtil();
  float escala = CAPACIDAD_REFERENCIA_L > 0 ? cap / CAPACIDAD_REFERENCIA_L : 1.0f;
  // Historial en la escala del modelo (se amplía con cada hora simulada; solo importan las últimas 24)
  float h[VENTANA_H + 1];
  int n = nHistorial;
  for (int i = 0; i < n; i++) h[i] = historial[i] / escala;
  float v = vActual;
  int horaBase = ahora.tm_hour;                     // t0 = hora actual truncada
  int dia0 = (ahora.tm_wday + 6) % 7;               // lunes = 0
  for (int k = 1; k <= horizonte; k++) {
    int pasos = k - 1;
    int hora = (horaBase + pasos) % 24;
    int dia = (dia0 + (horaBase + pasos) / 24) % 7;
    bool abast = conRed && hayAbastecimiento(hora);
    float ang = 2.0f * PI * hora / 24.0f;
    float x[NUM_VARIABLES];
    x[0] = sinf(ang);
    x[1] = cosf(ang);
    x[2] = (float)dia;
    x[3] = dia >= 5 ? 1.0f : 0.0f;
    x[4] = lag(h, n, 1);
    x[5] = lag(h, n, 2);
    x[6] = lag(h, n, 3);
    x[7] = lag(h, n, 24);
    x[8] = v / escala;
    x[9] = abast ? 1.0f : 0.0f;
    float qEsc = predecirConsumo(x);
    float q = qEsc * escala;
    float e = abast ? CAUDAL_BOMBA_LH : 0.0f;       // ingreso esperado solo en horas de abastecimiento
    v = fminf(cap, v - q + e);
    // Agregar al historial simulado (desplazar si ya hay 24)
    if (n < VENTANA_H) { h[n++] = qEsc; }
    else { for (int i = 0; i < VENTANA_H - 1; i++) h[i] = h[i + 1]; h[VENTANA_H - 1] = qEsc; }
    if (v <= vMin) return (float)k;
  }
  return -1.0f;
}

// @seccion Enviar la predicción al Arduino :: El LCD está conectado al Arduino, así que el ESP32 le devuelve por el pin GPIO17 (TX2) las horas que faltan para quedarse sin agua. Si con el horario de la red el tanque no se vacía, manda cuánto duraría sin recibir más agua.
// Formato: "T,<horas>"; -1 = sin predicción, 9999 = más de 30 días.
void enviarPrediccion(float vActual, float tMl) {
  struct tm ahora;
  int horas = -1;
  if (nHistorial > 0 && horaLocal(ahora)) {
    float t = tMl >= 0 ? tMl : tiempoML(vActual, false, HORIZONTE_SIN_RED_H);
    // La predicción cuenta desde el inicio de la hora actual: se descuentan los minutos ya pasados.
    horas = t < 0 ? 9999 : (int)fmaxf(0.0f, roundf(t - ahora.tm_min / 60.0f));
  }
  Serial2.printf("T,%d\n", horas);
}

// @seccion Arranque y ciclo principal :: Al encender se prepara el puerto serie, el Wi-Fi y la hora. Luego, cada vez que llega una línea del Arduino, se actualiza el consumo, se calculan baseline y ML y se publica todo por MQTT.
void procesarMedicion(const Medicion &m) {
  acumularConsumo(m, millis());
  publicar("alarma", m.alarma);
  publicar("bomba", m.bomba ? "1" : "0");
  if (!isnan(m.temperatura)) publicarNumero("temperatura", m.temperatura, 1);
  if (!m.valida) { Serial2.print("T,-1\n"); return; }  // sin lectura no hay nivel ni predicción
  publicarNumero("nivel", m.nivel, 3);
  publicarNumero("volumen", m.volumen, 2);
  publicarNumero("caudal_neto", m.caudal, 3);
  publicarNumero("t_baseline", tiempoBaseline(m.volumen), 2);
  float tMl = tiempoML(m.volumen, true, HORIZONTE_H);
  publicarNumero("t_ml", tMl, 2);
  enviarPrediccion(m.volumen, tMl);
}

void setup() {
  Serial.begin(115200);                               // monitor serie del PC (depuración)
  Serial2.begin(VELOCIDAD_SERIE, SERIAL_8N1, PIN_RX2, PIN_TX2);
  mqtt.setServer(MQTT_SERVIDOR, MQTT_PUERTO);
  conectarWifi();
  // Hora de Perú (UTC-5) por NTP
  configTime(ZONA_HORARIA_S, 0, SERVIDOR_NTP);
}

void loop() {
  conectarWifi();
  conectarMqtt();
  mqtt.loop();

  // Armar la línea que llega del Arduino
  while (Serial2.available()) {
    char c = (char)Serial2.read();
    if (c == '\r') continue;
    if (c == '\n') {
      lineaSerie[nSerie] = '\0';
      nSerie = 0;
      Medicion m;
      if (interpretarLinea(lineaSerie, m)) procesarMedicion(m);
    } else if (nSerie < sizeof(lineaSerie) - 1) {
      lineaSerie[nSerie++] = c;
    } else {
      nSerie = 0;                                     // línea demasiado larga: se descarta
    }
  }
}
