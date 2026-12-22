# Comparación sintético vs público

Los errores no son comparables en valor absoluto (L/h vs % del tanque/h); se compara la mejora relativa frente al baseline.

| Dataset | Modelo | MAE prueba | MAE baseline prueba | Mejora vs baseline |
|---|---|---|---|---|
| Sintético (L/h) | Regresión lineal | 10.851 | 19.438 | +44.2 % |
| Sintético (L/h) | Random Forest | 8.170 | 19.438 | +58.0 % |
| Sintético (L/h) | Gradient Boosting | 7.473 | 19.438 | +61.6 % |
| Público (Mendeley, Tanque 1) (% tanque/h) | Regresión lineal | 0.851 | 0.546 | -56.0 % |
| Público (Mendeley, Tanque 1) (% tanque/h) | Random Forest | 0.970 | 0.546 | -77.8 % |
| Público (Mendeley, Tanque 1) (% tanque/h) | Gradient Boosting | 0.882 | 0.546 | -61.7 % |

Filas útiles del público tras exigir rezagos completos: 558.

## Cuál se usa para la app

Se usa el **sintético**: la app necesita la variable `abastecimiento` por horarios de red (Cajamarca) y tiempo al vaciado con V_min, cosas que el público no tiene (su tanque se llena con bomba desde una cisterna, sin horario de red, y no trae volumen en litros). 
Resultado en el público: NINGÚN modelo supera al baseline en prueba (pocas filas útiles con rezagos completos, datos con huecos, consumo derivado de bajadas de nivel y sin variable de abastecimiento real). Es una limitación del dataset.