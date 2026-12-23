# Agua Tanques

Simulador de escritorio en 3D de un **sistema inteligente para monitorear y predecir la reserva de agua en tanques**. Mide el nivel, avisa cuando el agua se está acabando, llena el tanque sin que rebose y estima con IA **cuándo se quedará vacío**, teniendo en cuenta a qué hora llega el agua de la red.

Proyecto final del curso Tópicos Especiales en Sistemas Inteligentes (Ingeniería de Sistemas, Universidad Nacional de Cajamarca, 2026-II).

![Pantalla principal](simulacion/capturas/03_app_v1.jpg)

## Descargar e instalar

1. Entra en [Releases](https://github.com/JUANJOPROGRAM/CircuitSimulatorAgua/releases/latest) y descarga `AguaTanquesSetup-1.2.0.exe`.
2. Ábrelo y sigue los pasos. No pide permisos de administrador ni necesita instalar nada más.

La app avisa cuando hay una versión nueva. Al pulsar **Actualizar**, la descarga, la instala y se vuelve a abrir sola. También se puede buscar a mano en **Ajustes → Actualizaciones**. La versión 1.0.0 no tiene esta función: hay que instalar la siguiente a mano una vez.

Requiere Windows 10 (1809 o posterior) u 11 de 64 bits. El instalador no está firmado, así que Windows SmartScreen puede mostrar un aviso la primera vez.

## Qué se puede hacer

- **Simular:** subir o bajar el agua, cambiar la velocidad y elegir escenarios (día normal, estiaje, corte de servicio, falla del relé).
- **Tipo de casa:** elegir si gasta poco (100 a 350 L al día), normal (350 a 750) o mucho (750 a 1500) y ajustar los litros. Son rangos supuestos para la simulación.
- **Piezas:** quitar componentes o conectarlos en un pin equivocado y ver qué pasa. Las resistencias se pueden pulsar para ver sus ohmios y para qué sirven.
- **Código:** leer el programa del Arduino UNO y del ESP32, explicado por partes.
- **Ajustes:** consumo, temperatura, ruido del sensor, horario del agua y medidas del tanque.

Controles del 3D: arrastrar el fondo gira, clic derecho y arrastrar desplaza, la rueda acerca hacia el cursor.

![Circuito](simulacion/capturas/04_circuito_v1.jpg)

## Estructura

| Carpeta | Contenido |
|---|---|
| `simulacion/` | App de escritorio: C#, WinUI 3, .NET 10 y Direct3D 11 (Vortice) |
| `firmware/` | Programas del Arduino UNO y del ESP32 |
| `modelo/` | Entrenamiento en Python, métricas y modelo exportado |
| `datos/` | Datos sintéticos y datos públicos procesados |

## Ejecutar desde el código

Con el SDK de .NET 10:

```powershell
dotnet run --project simulacion/src/AguaTanques.Desktop/AguaTanques.Desktop.csproj
```

```powershell
dotnet test simulacion/tests/AguaTanques.Tests
```

Para generar el instalador en `simulacion/artifacts/` (requiere [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```powershell
pwsh -File simulacion/scripts/build-installer.ps1
```

## Modelo de IA y datos

El modelo predice el consumo de la hora siguiente y, con él, el tiempo hasta el vaciado. Se eligió Random Forest. En el conjunto de prueba:

| Método | Error medio del tiempo al vaciado |
|---|---|
| Método simple (consumo promedio) | 47,5 h |
| Random Forest | 14,1 h |

**Estos resultados se obtuvieron con datos sintéticos**, no con mediciones reales ni con datos de Cajamarca, y suponen que el horario de abastecimiento se conoce de antemano. Con el dataset público, ningún modelo superó al método simple. Los detalles están en [`modelo/resultados/`](modelo/resultados/resumen.md) y [`datos/`](datos/README.md).

La app parte de una casa típica y se ajusta a la que está midiendo: aprende cuántos litros gasta al día y a qué horas, y da más peso a los días recientes. En una prueba simulada de 5 días con el tanque lleno, el error medio bajó así:

| Casa simulada | Sin ajuste | Con ajuste | Método simple |
|---|---|---|---|
| Gasta 0,4 veces lo típico | 49,9 h | 5,2 h | 5,5 h |
| Típica | 3,7 h | 3,0 h | 3,1 h |
| Gasta 2,5 veces lo típico | 14,5 h | 1,7 h | 2,4 h |

Con el ajuste, la IA supera por poco al método simple. Si el gasto cambia de golpe, tarda varios días en adaptarse.

Para reentrenar, se ejecutan `generar_sintetico.py`, `entrenar.py` y `exportar.py` de `modelo/`, y luego se vuelve a compilar la app.

`datos/publico_horario.csv` deriva del *Household Water consumption dataset* (Nair et al., Mendeley Data, v2, 2018, [doi:10.17632/s6tt6j22p9.2](https://doi.org/10.17632/s6tt6j22p9.2)), con licencia [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Se modificó: las distancias se convirtieron a porcentaje de llenado y se agregaron por hora.

## Estado

El simulador es funcional. El prototipo físico todavía no está montado: el firmware no se ha probado en placas reales.
