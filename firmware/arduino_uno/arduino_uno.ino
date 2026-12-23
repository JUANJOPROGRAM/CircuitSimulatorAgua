/*
 * ARDUINO UNO R3 - Control local del tanque (escenario A, vivienda, prototipo de laboratorio)
 * Proyecto: Sistema inteligente para monitorear y predecir la reserva de agua (Cajamarca)
 *
 * Qué hace: mide el nivel de agua con un sensor ultrasónico JSN-SR04T, calcula el volumen, avisa con LEDs,
 * buzzer y pantalla LCD, controla la minibomba con un relé (on-off con histéresis) y envía los datos por
 * el puerto serie al ESP32. Usa las MISMAS ecuaciones, pines y parámetros que el simulador de escritorio.
 *
 * Bibliotecas: OneWire, DallasTemperature, LiquidCrystal_I2C (Wire viene con el IDE).
 */
#include <Wire.h>
#include <OneWire.h>
#include <DallasTemperature.h>
#include <LiquidCrystal_I2C.h>

// @seccion Parámetros del prototipo :: Aquí están todos los números que se pueden ajustar: tamaño del tanque, altura del sensor, hasta dónde se llena, cuándo suena la alarma y cada cuánto se mide. Cambiarlos aquí no obliga a tocar el resto del programa.
// Valores de Preajustes.Laboratorio del simulador (tanque de prueba pequeño).
const bool  TANQUE_CILINDRICO = true;   // true = cilindro (V = pi*r^2*h); false = prisma (V = L*A*h)
const float RADIO_M           = 0.15f;  // radio del tanque cilíndrico [m]
const float LARGO_M           = 0.30f;  // largo del tanque prismático [m]
const float ANCHO_M           = 0.24f;  // ancho del tanque prismático [m]
const float ALTURA_TANQUE_M   = 0.45f;  // altura del borde del tanque [m] (más arriba hay rebose)
const float HS_M              = 0.65f;  // altura del sensor sobre el fondo, Hs [m] (h_max + Δh queda a 25 cm: fuera de la zona ciega de 20 cm)
const float H_MAX_M           = 0.38f;  // nivel donde la bomba se corta, h_max [m]
const float DELTA_H_M         = 0.02f;  // histéresis: la bomba vuelve a ON si h < h_max - delta_h [m]
const float ALFA              = 0.30f;  // factor del filtro exponencial (0 a 1; más alto = reacciona más rápido)
const float UMBRAL_BAJO       = 0.25f;  // reserva baja: menos del 25 % del volumen útil
const float UMBRAL_CRITICO    = 0.10f;  // reserva crítica: menos del 10 % del volumen útil
const float ZONA_CIEGA_M      = 0.20f;  // el JSN-SR04T no mide bien a menos de ~20 cm
const float ALCANCE_MAX_M     = 6.00f;  // alcance máximo del JSN-SR04T (600 cm)
const float TEMP_POR_DEFECTO_C = 20.0f; // temperatura que se usa si falla el DS18B20
const unsigned long INTERVALO_MUESTREO_MS = 10000UL; // una medición completa cada 10 s
const unsigned long PAUSA_ENTRE_ECOS_MS   = 60UL;    // pausa entre los 5 pulsos de una medición
const uint8_t NUM_LECTURAS = 5;         // lecturas por medición (mediana de 5)
const uint8_t MIN_VALIDAS  = 3;         // mínimo de lecturas buenas para aceptar la medición
const unsigned long VELOCIDAD_SERIE = 9600UL; // baudios hacia el ESP32

// @seccion Conexión de los pines :: Cada componente se enchufa a un pin del Arduino. Esta lista dice cuál va dónde; debe coincidir con los cables del circuito y del simulador.
const uint8_t PIN_ONEWIRE = 2;   // DS18B20 DATA (con resistencia de 4,7 kOhm a 5 V)
const uint8_t PIN_LED_VERDE = 3; // LED verde + resistencia 220 Ohm
const uint8_t PIN_LED_AMBAR = 5; // LED ámbar + resistencia 220 Ohm
const uint8_t PIN_LED_ROJO  = 6; // LED rojo + resistencia 220 Ohm
const uint8_t PIN_RELE   = 7;    // IN del módulo relé (ACTIVO EN BAJO: LOW = bomba encendida)
const uint8_t PIN_BUZZER = 8;    // buzzer pasivo (se maneja con tone())
const uint8_t PIN_TRIG   = 9;    // JSN-SR04T TRIG
const uint8_t PIN_ECHO   = 10;   // JSN-SR04T ECHO
// LCD I2C en A4 (SDA) y A5 (SCL), dirección 0x27. Serial TX (D1) -> RX2 del ESP32 (GPIO16) con divisor 1k/2k.
// Serial RX (D0) <- TX2 del ESP32 (GPIO17), directo: devuelve la predicción que se muestra en el LCD.
const uint8_t DIRECCION_LCD = 0x27;
// Lógica del relé: el módulo con optoacoplador se activa con nivel BAJO en IN.
const uint8_t RELE_ON  = LOW;    // bomba encendida
const uint8_t RELE_OFF = HIGH;   // bomba apagada

// @seccion Preparar el sistema :: Al encender, el Arduino deja la bomba apagada, configura los pines, arranca la pantalla y el sensor de temperatura, y se prepara para la primera medición.
enum Estado { NORMAL, BAJO, CRITICO, ALTO, SIN_LECTURA };

OneWire busOneWire(PIN_ONEWIRE);
DallasTemperature sensorTemp(&busOneWire);
LiquidCrystal_I2C lcd(DIRECCION_LCD, 16, 2);

// Variables de estado (memoria del programa)
unsigned long tUltimoCiclo = 0;     // instante de la última medición completa
unsigned long tUltimoPulso = 0;     // instante del último pulso ultrasónico
bool midiendo = false;              // true mientras se toman las 5 lecturas
uint8_t nLecturas = 0;              // lecturas tomadas en la medición actual
unsigned long tiempos_us[NUM_LECTURAS]; // tiempos de vuelo del eco [microsegundos]
float dFiltrada = 0;                // distancia filtrada d~ [m]
bool hayFiltro = false;             // true cuando ya hay un primer valor filtrado
bool bombaOn = false;               // estado de la bomba (true = encendida)
float volumenAnterior = 0;          // volumen de la medición previa [L]
unsigned long tVolumenAnterior = 0; // instante de esa medición
bool hayVolumenAnterior = false;
Estado estadoAlarma = SIN_LECTURA;
bool sobrellenado = false;          // h >= h_max + delta_h (el control falló)
bool tempAusente = false;           // true si no se pudo leer el DS18B20
const int SIN_PREDICCION = -1;
int horasVaciado = SIN_PREDICCION;  // horas hasta quedarse sin agua, calculadas por el ESP32
unsigned long tPrediccion = 0;      // instante en que llegó esa predicción

void setup() {
  // La bomba debe quedar APAGADA desde el primer instante: se escribe el nivel antes de declarar la salida.
  digitalWrite(PIN_RELE, RELE_OFF);
  pinMode(PIN_RELE, OUTPUT);
  pinMode(PIN_TRIG, OUTPUT);
  pinMode(PIN_ECHO, INPUT);
  digitalWrite(PIN_TRIG, LOW);
  pinMode(PIN_LED_VERDE, OUTPUT);
  pinMode(PIN_LED_AMBAR, OUTPUT);
  pinMode(PIN_LED_ROJO, OUTPUT);
  pinMode(PIN_BUZZER, OUTPUT);

  Serial.begin(VELOCIDAD_SERIE);
  lcd.init();
  lcd.backlight();
  escribirLinea(0, "Tanque agua");
  escribirLinea(1, "Iniciando...");

  sensorTemp.begin();
  sensorTemp.setResolution(10);          // 10 bits: conversión en ~190 ms (no bloquea)
  sensorTemp.setWaitForConversion(false);

  // Las líneas que empiezan con '#' son avisos; el ESP32 las ignora.
  Serial.println(F("# timestamp,distancia,temperatura,nivel,volumen,caudal_neto,bomba,estado_alarma"));
  Serial.println(F("# unidades: ms,m,C,m,L,L/min,0/1,texto"));
  tUltimoCiclo = millis() - INTERVALO_MUESTREO_MS; // la primera medición sale de inmediato
}

// @seccion Medir la distancia :: El sensor lanza un pulso de ultrasonido y mide cuánto tarda el eco; con la velocidad del sonido (corregida por la temperatura del DS18B20) calcula la distancia al agua.
// Ec. (1): velocidad del sonido según la temperatura [m/s]
float velocidadSonido(float tC) {
  return 331.3f + 0.606f * tC;
}

// Lanza un pulso y devuelve el tiempo de vuelo del eco en microsegundos (0 = sin eco)
unsigned long medirTiempoEco() {
  digitalWrite(PIN_TRIG, LOW);
  delayMicroseconds(4);
  digitalWrite(PIN_TRIG, HIGH);
  delayMicroseconds(15);            // pulso de disparo (>10 us)
  digitalWrite(PIN_TRIG, LOW);
  return pulseIn(PIN_ECHO, HIGH, 36000UL); // espera máx. 36 ms (~6 m)
}

// Ec. (2): d = c(T) * t / 2   [m], con t en segundos
float distanciaDesdeTiempo(unsigned long t_us, float tC) {
  return velocidadSonido(tC) * ((float)t_us * 1.0e-6f) / 2.0f;
}

// Lee el DS18B20. Si no responde, usa 20 C y avisa (igual que el simulador).
float leerTemperatura() {
  float t = sensorTemp.getTempCByIndex(0);
  if (t <= -100.0f || t > 85.0f) {   // -127 = sensor desconectado; 85 = valor de arranque sin medir
    if (!tempAusente) Serial.println(F("# AVISO: DS18B20 sin lectura, se usa 20 C"));
    tempAusente = true;
    return TEMP_POR_DEFECTO_C;
  }
  tempAusente = false;
  return t;
}

// @seccion Filtrar el ruido :: Se toman 5 mediciones seguidas, se descartan las malas (zona ciega o sin eco), se queda la del medio (mediana) y luego se suaviza con el valor anterior para que la lectura no salte.
// Ec. (3): mediana de 5 + media móvil exponencial  d~k = alfa*mediana + (1-alfa)*d~(k-1)
// Devuelve false si la medición no es válida (menos de MIN_VALIDAS lecturas buenas).
bool filtrarDistancia(float tC, float &distanciaFiltrada) {
  float buenas[NUM_LECTURAS];
  uint8_t n = 0;
  for (uint8_t i = 0; i < NUM_LECTURAS; i++) {
    if (tiempos_us[i] == 0) continue;                     // sin eco
    float d = distanciaDesdeTiempo(tiempos_us[i], tC);
    if (d < ZONA_CIEGA_M || d > ALCANCE_MAX_M) continue;  // zona ciega o fuera de rango: lectura no válida
    buenas[n++] = d;
  }
  if (n < MIN_VALIDAS) return false;
  for (uint8_t i = 1; i < n; i++) {                       // ordenar (inserción, n <= 5)
    float x = buenas[i];
    int8_t j = i - 1;
    while (j >= 0 && buenas[j] > x) { buenas[j + 1] = buenas[j]; j--; }
    buenas[j + 1] = x;
  }
  float mediana = buenas[n / 2];
  dFiltrada = hayFiltro ? ALFA * mediana + (1.0f - ALFA) * dFiltrada : mediana;
  hayFiltro = true;
  distanciaFiltrada = dFiltrada;
  return true;
}

// @seccion Calcular nivel, volumen y caudal :: Con la distancia al agua se obtiene la altura del agua (h = Hs - d), con la forma del tanque se pasa a litros, y comparando con la medición anterior se sabe si el tanque se llena o se vacía.
// Nivel h = Hs - d~  [m]
float calcularNivel(float distancia) {
  return HS_M - distancia;
}

float areaBase() {
  return TANQUE_CILINDRICO ? PI * RADIO_M * RADIO_M : LARGO_M * ANCHO_M;
}

// Volumen [L]: cilindro V = pi*r^2*h; prisma V = L*A*h (x1000 para litros). Nivel limitado a [0, altura del tanque].
float calcularVolumen(float nivel) {
  float h = nivel;
  if (h < 0) h = 0;
  if (h > ALTURA_TANQUE_M) h = ALTURA_TANQUE_M;
  return areaBase() * h * 1000.0f;
}

// Volumen útil = V(h_max): base de los porcentajes de alarma [L]
float volumenUtil() {
  return calcularVolumen(H_MAX_M);
}

// Ec. (4): Q = (Vk - Vk-1) / dt  [L/min]  (negativo = consumo neto, positivo = llenado)
float calcularCaudalNeto(float volumen, unsigned long ahora) {
  float q = 0;
  if (hayVolumenAnterior) {
    float dtMin = (float)(ahora - tVolumenAnterior) / 60000.0f;
    if (dtMin > 0) q = (volumen - volumenAnterior) / dtMin;
  }
  volumenAnterior = volumen;
  tVolumenAnterior = ahora;
  hayVolumenAnterior = true;
  return q;
}

// @seccion Decidir la alarma :: Compara el volumen con el 25 % (reserva baja) y el 10 % (crítica) del volumen útil. Si el agua llega a h_max, el estado es ALTO. Sin lectura válida queda SIN LECTURA.
Estado evaluarAlarma(float volumen, float nivel) {
  if (nivel >= H_MAX_M) return ALTO;
  float util = volumenUtil();
  float fraccion = util > 0 ? volumen / util : 0;
  if (fraccion < UMBRAL_CRITICO) return CRITICO;
  if (fraccion < UMBRAL_BAJO) return BAJO;
  return NORMAL;
}

const char* textoEstado(Estado e) {
  switch (e) {
    case NORMAL: return "NORMAL";
    case BAJO: return "BAJO";
    case CRITICO: return "CRITICO";
    case ALTO: return "ALTO";
    default: return "SIN_LECTURA";
  }
}

// @seccion Controlar la bomba :: La bomba se apaga cuando el agua llega a h_max y solo se vuelve a encender si baja de h_max menos un margen (histéresis). Así no se prende y apaga sin parar. Si no hay lectura, la bomba se apaga por seguridad.
// Control on-off con histéresis: OFF si h >= h_max; ON si h < h_max - delta_h; en medio mantiene su estado.
void controlarBomba(bool lecturaValida, float nivel) {
  if (!lecturaValida) bombaOn = false;                    // modo seguro
  else if (nivel >= H_MAX_M) bombaOn = false;
  else if (nivel < H_MAX_M - DELTA_H_M) bombaOn = true;
  // El módulo relé es ACTIVO EN BAJO: LOW enciende la bomba, HIGH la apaga.
  digitalWrite(PIN_RELE, bombaOn ? RELE_ON : RELE_OFF);
}

// @seccion Sonar el buzzer :: El buzzer avisa con ritmos distintos: reserva baja = dos pitidos lentos cada ~2,5 s; crítica = pitidos rápidos; sobrellenado = sirena de dos tonos. Al llegar a h_max sin pasarlo no pita. Funciona sin pausas bloqueantes.
struct Paso { uint16_t hz; uint16_t ms; };  // hz = 0 es silencio
const Paso PATRON_BAJO[]    = { {2000,160}, {0,120}, {2000,160}, {0,2200} };
const Paso PATRON_CRITICO[] = { {2900,100}, {0,70}, {2900,100}, {0,70}, {2900,100}, {0,70}, {2900,100}, {0,300} };
const Paso PATRON_ALTO[]    = { {1600,300}, {1150,300}, {1600,300}, {1150,300}, {0,350} };
const Paso* patronActual = nullptr;
uint8_t nPasos = 0, pasoActual = 0;
unsigned long tPaso = 0;

void aplicarPaso() {
  if (patronActual[pasoActual].hz > 0) tone(PIN_BUZZER, patronActual[pasoActual].hz);
  else noTone(PIN_BUZZER);
}

// Elige el patrón según el estado; si cambia, lo reinicia.
void elegirPatron() {
  const Paso* nuevo = nullptr;
  uint8_t n = 0;
  if (estadoAlarma == BAJO) { nuevo = PATRON_BAJO; n = sizeof(PATRON_BAJO) / sizeof(Paso); }
  else if (estadoAlarma == CRITICO) { nuevo = PATRON_CRITICO; n = sizeof(PATRON_CRITICO) / sizeof(Paso); }
  else if (estadoAlarma == ALTO && sobrellenado) { nuevo = PATRON_ALTO; n = sizeof(PATRON_ALTO) / sizeof(Paso); }
  if (nuevo == patronActual) return;
  patronActual = nuevo;
  nPasos = n;
  pasoActual = 0;
  tPaso = millis();
  if (patronActual) aplicarPaso(); else noTone(PIN_BUZZER);
}

// Se llama en cada vuelta del loop: avanza el patrón con millis(), sin delay().
void actualizarBuzzer(unsigned long ahora) {
  if (!patronActual) return;
  if (ahora - tPaso >= patronActual[pasoActual].ms) {
    pasoActual = (pasoActual + 1) % nPasos;
    tPaso = ahora;
    aplicarPaso();
  }
}

// @seccion Mostrar en LEDs y pantalla :: Los LEDs dan el semáforo (verde normal, ámbar reserva baja, rojo crítico, alto o sin lectura). La pantalla LCD muestra lo más importante: arriba, los litros que quedan y el estado del tanque; abajo, en cuánto tiempo se acaba el agua según el ESP32.
void escribirLinea(uint8_t fila, const char* texto) {
  char buf[17];
  snprintf(buf, sizeof(buf), "%-16s", texto);  // rellena con espacios hasta 16 caracteres
  lcd.setCursor(0, fila);
  lcd.print(buf);
}

void actualizarLeds() {
  digitalWrite(PIN_LED_VERDE, estadoAlarma == NORMAL ? HIGH : LOW);
  digitalWrite(PIN_LED_AMBAR, estadoAlarma == BAJO ? HIGH : LOW);
  digitalWrite(PIN_LED_ROJO, (estadoAlarma == CRITICO || estadoAlarma == ALTO || estadoAlarma == SIN_LECTURA) ? HIGH : LOW);
}

// Línea 1: litros a la izquierda y estado a la derecha. Ej.: "18 L      NORMAL"
// Línea 2: cuándo se acaba el agua.                      Ej.: "Acaba en 1d 11h"
void actualizarLcd(bool lecturaValida, float volumen) {
  char litros[9] = "-- L", linea[17], num[8];
  if (lecturaValida) {
    bool enM3 = volumen >= 10000.0f;
    dtostrf(enM3 ? volumen / 1000.0f : volumen, 1, 0, num);
    snprintf(litros, sizeof(litros), enM3 ? "%s m3" : "%s L", num);
  }
  const char* est = "SIN LECTURA";
  switch (estadoAlarma) {
    case NORMAL: est = "NORMAL"; break;
    case BAJO: est = "POCA AGUA"; break;
    case CRITICO: est = "CRITICO"; break;
    case ALTO: est = sobrellenado ? "REBOSE!" : "LLENO"; break;
    default: break;
  }
  memset(linea, ' ', 16);                              // litros a la izquierda, estado a la derecha
  memcpy(linea, litros, strlen(litros));
  strcpy(linea + 16 - strlen(est), est);
  escribirLinea(0, linea);

  int h = horasVaciado;
  if (!lecturaValida || h < 0 || millis() - tPrediccion > 60000UL) strcpy(linea, "Sin prediccion"); // sin noticias del ESP32
  else if (h >= 9999) strcpy(linea, "Acaba en +30 d");
  else if (h == 0) strcpy(linea, lcdAguaAcabada(volumen) ? "Agua acabada" : "Acaba en <1 h");
  else if (h < 24) snprintf(linea, sizeof(linea), "Acaba en %d h", h);
  else snprintf(linea, sizeof(linea), "Acaba en %dd %dh", h / 24, h % 24);
  escribirLinea(1, linea);
}

// Queda solo la reserva mínima (V_min = 10 % del volumen útil, igual que en el ESP32)
bool lcdAguaAcabada(float volumen) {
  return volumen <= UMBRAL_CRITICO * volumenUtil();
}

// @seccion Recibir la predicción del ESP32 :: Después de cada medición, el ESP32 contesta por el pin D0 con una línea corta, por ejemplo «T,35»: faltan 35 horas para quedarse sin agua. Se guarda para mostrarla en el LCD.
void leerPrediccion() {
  static char buf[12];
  static uint8_t n = 0;
  while (Serial.available()) {
    char c = (char)Serial.read();
    if (c == '\r') continue;
    if (c == '\n') {
      buf[n] = '\0';
      n = 0;
      if (buf[0] == 'T' && buf[1] == ',') {
        horasVaciado = atoi(buf + 2);
        tPrediccion = millis();
      }
    } else if (n < sizeof(buf) - 1) buf[n++] = c;
    else n = 0;                       // línea demasiado larga: se descarta
  }
}

// @seccion Enviar los datos al ESP32 :: Cada medición se manda por el cable serie como una línea de texto separada por comas (formato CSV, Tabla IX del informe). El ESP32 la lee y la publica por Wi-Fi.
// Formato: timestamp(ms),distancia(m),temperatura(C),nivel(m),volumen(L),caudal_neto(L/min),bomba,estado_alarma
// Si la lectura no es válida, distancia, nivel, volumen y caudal van vacíos.
void enviarCsv(unsigned long ahora, bool lecturaValida, float distancia, float temp, float nivel, float volumen, float caudal) {
  Serial.print(ahora);
  Serial.print(',');
  if (lecturaValida) Serial.print(distancia, 3);
  Serial.print(',');
  Serial.print(temp, 1);
  Serial.print(',');
  if (lecturaValida) Serial.print(nivel, 3);
  Serial.print(',');
  if (lecturaValida) Serial.print(volumen, 2);
  Serial.print(',');
  if (lecturaValida) Serial.print(caudal, 3);
  Serial.print(',');
  Serial.print(bombaOn ? 1 : 0);
  Serial.print(',');
  Serial.println(textoEstado(estadoAlarma));
}

// @seccion Ciclo principal :: Repite sin parar: hace sonar el buzzer, y cada 10 s toma 5 pulsos del sensor, filtra, calcula, decide la alarma, controla la bomba, actualiza LEDs y pantalla, y envía los datos.
// Procesa una medición completa (ya con las 5 lecturas tomadas).
void procesarMedicion() {
  unsigned long ahora = millis();
  float temp = leerTemperatura();
  float distancia = 0, nivel = 0, volumen = 0, caudal = 0;
  bool valida = filtrarDistancia(temp, distancia);
  if (valida) {
    nivel = calcularNivel(distancia);
    volumen = calcularVolumen(nivel);
    caudal = calcularCaudalNeto(volumen, ahora);
    estadoAlarma = evaluarAlarma(volumen, nivel);
    sobrellenado = nivel >= H_MAX_M + DELTA_H_M;
  } else {
    estadoAlarma = SIN_LECTURA;
    sobrellenado = false;
    hayVolumenAnterior = false;       // sin lectura no se calcula caudal
  }
  controlarBomba(valida, nivel);
  elegirPatron();
  actualizarLeds();
  actualizarLcd(valida, volumen);
  enviarCsv(ahora, valida, distancia, temp, nivel, volumen, caudal);
}

void loop() {
  unsigned long ahora = millis();
  actualizarBuzzer(ahora);
  leerPrediccion();

  // Empezar una medición cuando toca (cada INTERVALO_MUESTREO_MS)
  if (!midiendo && ahora - tUltimoCiclo >= INTERVALO_MUESTREO_MS) {
    midiendo = true;
    nLecturas = 0;
    tUltimoCiclo = ahora;
    tUltimoPulso = ahora - PAUSA_ENTRE_ECOS_MS;   // el primer pulso sale enseguida
    sensorTemp.requestTemperatures();             // el DS18B20 convierte mientras se toman los ecos
  }

  // Tomar un pulso cada PAUSA_ENTRE_ECOS_MS hasta completar las 5 lecturas
  if (midiendo && ahora - tUltimoPulso >= PAUSA_ENTRE_ECOS_MS) {
    tUltimoPulso = ahora;
    tiempos_us[nLecturas++] = medirTiempoEco();
    if (nLecturas >= NUM_LECTURAS) {
      midiendo = false;
      procesarMedicion();
    }
  }
}
