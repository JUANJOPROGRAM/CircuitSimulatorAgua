# Datos del proyecto

## 1) `sintetico.csv` — DATASET SINTÉTICO (no son mediciones reales)

Generado por `modelo/generar_sintetico.py` (semilla 42, reproducible). Metadatos en `sintetico_meta.json`.
**No debe presentarse en el informe como medición real ni como datos de Cajamarca/SEDACAJ.**

- 8 semanas horarias (1344 filas), desde 2026-09-07 00:00 (lunes).
- Tanque de referencia, escenario A (vivienda): cilíndrico, r = 0,50 m, altura útil h_max = 1,27 m
  (capacidad ≈ 997,5 L; la norma IS.010 citada en el informe pide mínimo 1000 L), Hs = 1,55 m
  (a h_max quedan 28 cm sobre el agua, mayor que la zona ciega de 20 cm), V_min = 10 % de la capacidad.
- Consumo (demanda): supuesto sintético de una familia de 4–5 personas, ~450–650 L/día, picos de mañana
  (6–9 h) y noche (18–22 h), madrugada casi nula, fin de semana con pico de mañana más tarde y más uso a
  mediodía, ruido multiplicativo (lognormal) y algunas horas sin consumo. No es un dato de Cajamarca.
- Abastecimiento por sectores (variable clave): A = 05:00–10:00 diario (usado); B = 14:00–18:00 días
  alternos; C = 20:00–23:00 lun/mié/vie/dom. Se agregan cortes de servicio aleatorios (1–3 días; el último
  cae en el tramo final para que el conjunto de prueba tenga un vaciado) y 2 semanas de estiaje (semanas 5 y 6)
  con la ventana reducida a la mitad. `abastecimiento` = 1 si hubo suministro esa hora.
- Llenado: minibomba de 600 L/h con histéresis (OFF si h ≥ h_max, ON si h < h_max − 0,05 m) y solo si hay
  abastecimiento; simulado minuto a minuto. Si el tanque se vacía, el consumo se limita al agua disponible.
- Temperatura del aire: ciclo diario 8–20 °C aprox. + ruido. Distancia = Hs − h con ruido de sensor σ = 0,3 cm.
  `nivel` y `volumen` se derivan de la distancia medida (h = Hs − d; V = π r² h); `caudal_neto` = (V_k − V_{k−1})/Δt
  en L/min (ec. 4).

Columnas: `timestamp, distancia (cm), temperatura (°C), nivel (m), volumen (L), caudal_neto (L/min), bomba (0/1),
abastecimiento (0/1), estado_alarma (normal/bajo/critico/alto), consumo (L en esa hora, verdad de terreno)`.

## 2) `publico_horario.csv` — dataset público (Mendeley Data)

*Household Water consumption dataset*, Nair et al., Mendeley Data, v2 (2018-07-19), DOI 10.17632/s6tt6j22p9.2.
Descargado con la API pública de Mendeley (solo la carpeta del Tanque 1: 13 hojas + `Data Description.txt`
y `Tank 1-Data Description.xlsx`) a `datos/raw/mendeley/` (ignorada por git).

- **Licencia declarada por Mendeley (API):** "Creative Commons Attribution 4.0 International"
  (CC BY 4.0, http://creativecommons.org/licenses/by/4.0). Hay que citar la fuente y declarar que se hicieron
  cambios (conversión a nivel/porcentaje y agregación horaria).
- Contenido: distancia (cm) del sensor ultrasónico al agua del Tanque 1, de 2018-02-14 a 2018-04-03,
  con huecos entre archivos. La descripción dice 19 cm = lleno y 88 cm = vacío y da
  `porcentaje = 100 − 100·(d − 19)/(88 − 19)` (verificado en `Data Description.txt`); lo registrado ya trae la
  calibración del autor. Aunque la descripción habla de una lectura cada 15 s, las marcas de tiempo muestran
  ~39 s entre lecturas.
- No se conocen las dimensiones del tanque, así que **no hay litros**: el consumo se expresa en % del tanque por hora.
- Conversión (`modelo/dataset_publico.py`): % de llenado, mediana móvil de 15 muestras, agregación horaria,
  llenado detectado cuando la subida acumulada de la hora supera 2 %, consumo = suma de bajadas en horas
  sin llenado y con ≥ 30 muestras. Resultado: 1156 horas (1050 con datos, 115 con llenado, 926 con consumo derivado).
- Limitaciones: el tanque se llena con bomba desde una cisterna, sin horario de red; el vaciado del calentador
  solar (00–03 h) distorsiona el perfil nocturno; `abastecimiento` se aproxima con el llenado detectado.
- Comparación de modelos: ver `modelo/resultados/comparacion_datasets.md`. Con este dataset ningún modelo supera
  al baseline (pocas filas útiles con rezagos completos); la app usa el sintético.
