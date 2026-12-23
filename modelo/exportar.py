# -*- coding: utf-8 -*-
"""Paso 2.3: exporta el modelo elegido a modelo/export/modelo_consumo.json
(contrato con la app C#) y coeficientes_arduino.h (regresion lineal para el UNO).
Despues recarga el JSON y re-evalua 50 vectores con un evaluador propio (sin sklearn).
Requiere haber corrido antes entrenar.py.
"""
import copy
import json
import math
from datetime import datetime
from pathlib import Path

import joblib
import numpy as np
import pandas as pd

import comun as c

RAIZ = Path(__file__).resolve().parents[1]
RES = RAIZ / "modelo" / "resultados"
SAL = RAIZ / "modelo" / "export"
SAL.mkdir(parents=True, exist_ok=True)


def redondear(m):
    """Redondea a 6 decimales umbrales y valores de hoja (no escala/base/coeficientes)."""
    m = copy.deepcopy(m)
    if m["arboles"]:
        for t in m["arboles"]["arboles"]:
            t["umbral"] = [round(u, 6) for u in t["umbral"]]
            t["valor"] = [round(v, 6) for v in t["valor"]]
    return m


def main():
    est = joblib.load(RES / "_entrenados.joblib")
    elegido, dicts, res = est["elegido"], est["dicts"], est["res"]
    meta = est["meta"]
    m = dicts[elegido]
    lineal = dicts["lineal"]["lineal"]

    # Vectores de prueba: 50 filas repartidas en el conjunto de prueba
    Xp, pp = est["X_prueba"].reset_index(drop=True), est["pred_prueba"][elegido]
    idx = np.linspace(0, len(Xp) - 1, 50).astype(int)
    vectores = [{"x": [round(float(v), 9) for v in Xp.iloc[i]], "y": round(float(pp[i]), 6)} for i in idx]

    # Casos de tiempo al vaciado (10), repartidos entre los casos de prueba
    df = pd.read_csv(RAIZ / "datos" / "sintetico.csv", parse_dates=["timestamp"])
    cons, vol, ab = df["consumo"].to_numpy(), df["volumen"].to_numpy(), df["abastecimiento"].to_numpy()
    n = len(df)
    casos_src = est["casos"]
    sel = np.linspace(0, len(casos_src) - 1, 10).astype(int)
    casos = []
    for s in sel:
        k = casos_src[s]
        i = k["i"]
        aa = []
        for j in range(168):
            idx2 = i + 1 + j
            while idx2 >= n:
                idx2 -= 168
            aa.append(int(ab[idx2]))
        hist = [round(float(v), 3) for v in cons[i - 23:i + 1]]
        t0 = k["t0"].to_pydatetime()
        tr = c.t_baseline(vol[i], hist)
        tm = c.t_ml(m, vol[i], hist, t0.hour, t0.weekday(), lambda j, aa=aa: aa[j])
        casos.append({"t0": t0.isoformat(), "v_actual": round(float(vol[i]), 2), "hist": hist,
                      "abast": aa, "t_ref": None if math.isinf(tr) else round(tr, 9), "t_ml": tm})

    horarios = {k: [list(v) for v in s["ventanas"]] for k, s in meta["sectores"].items()}
    dias = {k: s["dias"] for k, s in meta["sectores"].items()}
    obj = {
        "version": 1, "sintetico": True, "generado": datetime.now().isoformat(timespec="seconds"),
        "dataset": "datos/sintetico.csv", "sector": meta["sector"],
        "features": c.FEATURES,
        "capacidad_referencia_l": round(c.CAPACIDAD_L, 6), "v_min_l": round(c.V_MIN_L, 6),
        "caudal_llenado_lh": c.CAUDAL_LLENADO_LH,
        # Consumo diario medio de la casa de entrenamiento: la app escala la prediccion a lo que gasta cada usuario
        "consumo_diario_referencia_l": round(float(np.mean(cons)) * 24, 6),
        "modelo_elegido": elegido, "supera_baseline": bool(est["supera"]),
        "lineal": lineal,
        "arboles": m["arboles"],
        "metricas": {"consumo_l_h": res["sintetico"]["consumo"],
                     "tiempo_vaciado_prueba": res["sintetico"]["tiempo_vaciado_prueba"],
                     "hiperparametros": res["sintetico"]["hiperparametros"][elegido]},
        "horarios_sector": horarios,
        "horarios_sector_dias": dias,
        "nota_float32": "Para arboles: convertir x a float32 antes de comparar con el umbral (como scikit-learn).",
        "vectores_prueba": vectores,
        "casos_tiempo": casos,
    }
    obj = redondear(obj) if False else obj
    if obj["arboles"]:
        obj["arboles"] = redondear({"arboles": obj["arboles"]})["arboles"]
    ruta = SAL / "modelo_consumo.json"
    ruta.write_text(json.dumps(obj, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"JSON: {ruta} ({ruta.stat().st_size / 1e6:.2f} MB), modelo elegido: {elegido}")

    # Cabecera Arduino (regresion lineal)
    h = ["// Coeficientes de la regresion lineal (consumo de la hora siguiente, L/h).",
         "// Generado por modelo/exportar.py con datos SINTETICOS. Orden de variables:",
         "// " + ", ".join(c.FEATURES), "#ifndef COEFICIENTES_ARDUINO_H", "#define COEFICIENTES_ARDUINO_H", "",
         f"const float intercepto_lineal = {lineal['intercepto']:.6f}f;",
         f"const float coef_lineal[{len(c.FEATURES)}] = {{"]
    h += [f"  {v:.6f}f{',' if i < 9 else ''}  // {f}" for i, (v, f) in enumerate(zip(lineal["coeficientes"], c.FEATURES))]
    h += ["};", "", "#endif", ""]
    (SAL / "coeficientes_arduino.h").write_text("\n".join(h), encoding="utf-8")

    # Verificacion: recargar JSON y evaluar sin sklearn
    r = json.loads(ruta.read_text(encoding="utf-8"))
    mm = {"lineal": r["lineal"], "arboles": r["arboles"]}
    dif = max(abs(c.predecir(mm, v["x"]) - v["y"]) for v in r["vectores_prueba"])
    # La y de Python esta recortada a >= 0 (como en la app); se compara contra eso
    dif_rec = max(abs(max(0.0, c.predecir(mm, v["x"])) - v["y"]) for v in r["vectores_prueba"])
    ok_t = sum(1 for k in r["casos_tiempo"]
               if c.t_ml(mm, k["v_actual"], k["hist"], datetime.fromisoformat(k["t0"]).hour,
                         datetime.fromisoformat(k["t0"]).weekday(), lambda j, k=k: k["abast"][j]) == k["t_ml"])
    print(f"VERIFICACION: max |dif| 50 vectores = {dif:.2e} (con recorte a 0: {dif_rec:.2e}) -> "
          f"{'OK' if dif_rec < 1e-4 else 'FALLA'}")
    print(f"Casos de tiempo reproducidos desde el JSON: {ok_t}/10")
    print("Ejemplos t_ref/t_ml:", [(k["t_ref"], k["t_ml"]) for k in r["casos_tiempo"]])
    return 0 if dif_rec < 1e-4 else 1


if __name__ == "__main__":
    raise SystemExit(main())
