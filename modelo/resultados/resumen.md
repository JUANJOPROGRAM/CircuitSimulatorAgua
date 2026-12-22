# Resultados del entrenamiento (datos SINTÉTICOS)

Dataset: `datos/sintetico.csv` (sintético, no son mediciones reales). Partición cronológica 70/15/15 (923/199/198 filas). Objetivo: consumo de la hora siguiente (L/h).

## Consumo de la hora siguiente (L/h)

| Modelo | MAE val | RMSE val | R² val | MAE prueba | RMSE prueba | R² prueba |
|---|---|---|---|---|---|---|
| Baseline (media 24 h) | 18.85 | 24.70 | -0.018 | 19.44 | 26.80 | 0.028 |
| Regresión lineal | 9.88 | 15.36 | 0.606 | 10.85 | 17.29 | 0.595 |
| Random Forest | 6.93 | 12.20 | 0.752 | 8.17 | 14.08 | 0.732 |
| Gradient Boosting | 7.52 | 12.83 | 0.725 | 7.47 | 13.22 | 0.763 |

**Modelo elegido:** Random Forest (menor MAE de validación y supera al baseline).

## Tiempo al vaciado en el conjunto de prueba (MAE en horas)

Casos con vaciado real dentro de 168 h: 140. Supuesto: el horario de abastecimiento (y los cortes) se conocen de antemano.

| Método | MAE (h) |
|---|---|
| Baseline, ec. (5) | 47.51 |
| ML ec. (6), Regresión lineal | 48.24 |
| ML ec. (6), Random Forest | 14.09 |
| ML ec. (6), Gradient Boosting | 14.89 |

El ML del modelo elegido supera al baseline en tiempo al vaciado.

## Hiperparámetros elegidos (TimeSeriesSplit, 5 particiones)

- Regresión lineal: `{}`
- Random Forest: `{'max_depth': 10, 'min_samples_leaf': 1, 'n_estimators': 100}`
- Gradient Boosting: `{'learning_rate': 0.1, 'max_depth': 4, 'n_estimators': 100}`

Gráficos: ver los PNG de esta carpeta.