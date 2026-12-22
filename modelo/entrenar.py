# -*- coding: utf-8 -*-
"""Paso 2.2: entrenamiento y evaluacion del modelo de consumo de la hora siguiente.

Candidatos: regresion lineal, Random Forest, Gradient Boosting (scikit-learn)
+ baseline (ec. 5). Particion cronologica 70/15/15, TimeSeriesSplit(5) para
hiperparametros. Tambien evalua el tiempo al vaciado: baseline (5) vs ML (6).
Salida: modelo/resultados/ (metricas.json, resumen.md, comparacion_datasets.md, PNG).
"""
import json
import warnings
from pathlib import Path

import joblib
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
from sklearn.ensemble import GradientBoostingRegressor, RandomForestRegressor
from sklearn.linear_model import LinearRegression
from sklearn.metrics import mean_absolute_error, mean_squared_error, r2_score
from sklearn.model_selection import GridSearchCV, TimeSeriesSplit

import comun as c

warnings.filterwarnings("ignore")
RAIZ = Path(__file__).resolve().parents[1]
RES = RAIZ / "modelo" / "resultados"
RES.mkdir(parents=True, exist_ok=True)
SEMILLA = 42
NOMBRES = {"lineal": "Regresión lineal", "random_forest": "Random Forest",
           "gradient_boosting": "Gradient Boosting"}
COLORES = {"real": "#222222", "baseline": "#E4572E", "lineal": "#2E86DE",
           "random_forest": "#27AE60", "gradient_boosting": "#8E44AD"}


# ---------------------------------------------------------------- utilidades
def metricas(y, p):
    return {"mae": float(mean_absolute_error(y, p)),
            "rmse": float(np.sqrt(mean_squared_error(y, p))),
            "r2": float(r2_score(y, p))}


def arboles_a_dict(est):
    """Convierte un arbol de sklearn al formato del contrato JSON (hoja: feature = -1)."""
    t = est.tree_
    hoja = t.children_left == -1
    return {"feature": [int(-1 if h else f) for f, h in zip(t.feature, hoja)],
            "umbral": [float(u) for u in t.threshold],
            "izq": [int(i) for i in t.children_left],
            "der": [int(i) for i in t.children_right],
            "valor": [float(v) for v in t.value[:, 0, 0]]}


def a_dict(nombre, mdl, lineal):
    """Representacion independiente de sklearn. 'lineal' siempre se incluye."""
    d = {"lineal": lineal, "arboles": None}
    if nombre == "random_forest":
        d["arboles"] = {"tipo": nombre, "base": 0.0, "escala": 1.0 / len(mdl.estimators_),
                        "arboles": [arboles_a_dict(e) for e in mdl.estimators_]}
    elif nombre == "gradient_boosting":
        base = float(mdl.init_.predict(np.zeros((1, mdl.n_features_in_)))[0])
        d["arboles"] = {"tipo": nombre, "base": base, "escala": float(mdl.learning_rate),
                        "arboles": [arboles_a_dict(e[0]) for e in mdl.estimators_]}
    return d


def entrenar_modelos(X, y, base_pred):
    """Ajusta los 3 candidatos con rejilla + TimeSeriesSplit. X: DataFrame (orden cronologico)."""
    n = len(X)
    i1, i2 = int(n * 0.70), int(n * 0.85)
    cortes = {"entrenamiento": slice(0, i1), "validacion": slice(i1, i2), "prueba": slice(i2, n)}
    xt, yt = X.iloc[cortes["entrenamiento"]], y[cortes["entrenamiento"]]
    cv = TimeSeriesSplit(n_splits=5)
    candidatos = {
        "lineal": (LinearRegression(), {}),
        "random_forest": (RandomForestRegressor(random_state=SEMILLA, n_jobs=1),
                          {"n_estimators": [100, 150], "max_depth": [6, 10],
                           "min_samples_leaf": [1, 5]}),
        "gradient_boosting": (GradientBoostingRegressor(loss="squared_error", random_state=SEMILLA),
                              {"n_estimators": [100, 200, 300], "max_depth": [2, 3, 4],
                               "learning_rate": [0.05, 0.1]}),
    }
    out = {"cortes": cortes, "modelos": {}, "metricas": {}, "pred": {}, "params": {}}
    for nom, (mdl, rej) in candidatos.items():
        if rej:
            gs = GridSearchCV(mdl, rej, cv=cv, scoring="neg_mean_absolute_error", n_jobs=1)
            gs.fit(xt, yt)
            mdl, out["params"][nom] = gs.best_estimator_, gs.best_params_
        else:
            mdl.fit(xt, yt)
            out["params"][nom] = {}
        out["modelos"][nom] = mdl
        out["pred"][nom] = np.maximum(0, mdl.predict(X))
        out["metricas"][nom] = {k: metricas(y[s], out["pred"][nom][s])
                                for k, s in cortes.items() if k != "entrenamiento"}
    out["metricas"]["baseline"] = {k: metricas(y[s], base_pred[s])
                                   for k, s in cortes.items() if k != "entrenamiento"}
    return out


def elegir(metr):
    """Menor MAE en validacion; debe superar al baseline (MAE de consumo en validacion)."""
    mae_b = metr["baseline"]["validacion"]["mae"]
    mejores = sorted(["lineal", "random_forest", "gradient_boosting"],
                     key=lambda m: metr[m]["validacion"]["mae"])
    ganadores = [m for m in mejores if metr[m]["validacion"]["mae"] < mae_b]
    if ganadores:
        return ganadores[0], True
    return mejores[0], False


# ---------------------------------------------------------------- sintetico
def preparar_sintetico():
    df = pd.read_csv(RAIZ / "datos" / "sintetico.csv", parse_dates=["timestamp"])
    meta = json.loads((RAIZ / "datos" / "sintetico_meta.json").read_text(encoding="utf-8"))
    cons = df["consumo"].to_numpy()
    vol = df["volumen"].to_numpy()
    ab = df["abastecimiento"].to_numpy()
    n = len(df)
    filas, idx = [], []
    for t in range(24, n):
        ts = df["timestamp"].iloc[t]
        filas.append(c.vector_x(ts.hour, ts.dayofweek, cons[:t], vol[t - 1], ab[t]))
        idx.append(t)
    X = pd.DataFrame(filas, columns=c.FEATURES)
    y = cons[24:]
    base = np.array([np.mean(cons[t - 24:t]) for t in range(24, n)])
    return df, meta, X, y, base


def evaluar_tiempo_vaciado(df, modelos_dict, i_ini):
    """Para cada hora i >= i_ini (fin de la hora i): real vs baseline (5) vs ML (6)."""
    cons = df["consumo"].to_numpy()
    vol = df["volumen"].to_numpy()
    ab = df["abastecimiento"].to_numpy()
    n = len(df)
    ts = df["timestamp"]
    casos = []
    for i in range(i_ini, n - 1):
        if vol[i] <= c.V_MIN_L:
            continue
        sig = np.where(vol[i + 1:] <= c.V_MIN_L)[0]
        if len(sig) == 0:
            continue
        k_real = int(sig[0]) + 1
        if k_real > c.HORIZONTE_H:
            continue

        def abast_fn(j, i=i):
            idx = i + 1 + j
            while idx >= n:
                idx -= 168
            return int(ab[idx])
        hist = cons[:i + 1]
        t_next = ts.iloc[i] + pd.Timedelta(hours=1)
        caso = {"i": i, "t0": t_next, "v_actual": float(vol[i]), "k_real": k_real,
                "t_ref": min(c.t_baseline(vol[i], hist), c.HORIZONTE_H)}
        for nom, m in modelos_dict.items():
            r = c.t_ml(m, vol[i], hist, t_next.hour, t_next.dayofweek, abast_fn)
            caso[nom] = c.HORIZONTE_H if r is None else r
        casos.append(caso)
    return casos


def resumen_tiempo(casos, nombres):
    if not casos:
        return None
    real = np.array([k["k_real"] for k in casos])
    out = {"n_casos": len(casos),
           "baseline_mae_h": float(np.mean(np.abs(np.array([k["t_ref"] for k in casos]) - real)))}
    for nom in nombres:
        out[nom + "_mae_h"] = float(np.mean(np.abs(np.array([k[nom] for k in casos]) - real)))
    return out


# ---------------------------------------------------------------- publico
def entrenar_publico():
    f = RAIZ / "datos" / "publico_horario.csv"
    if not f.exists():
        return None
    h = pd.read_csv(f, parse_dates=["timestamp"]).set_index("timestamp")
    h = h.asfreq("h")
    cons = h["consumo_pct"]
    pct = h["pct_llenado"]
    base = cons.rolling(24, min_periods=12).mean().shift(1)
    d = pd.DataFrame({"y": cons, "lag1": cons.shift(1), "lag2": cons.shift(2),
                      "lag3": cons.shift(3), "lag24": cons.shift(24),
                      "volumen": pct.shift(1), "abastecimiento": h["abastecimiento"].fillna(0),
                      "base": base})
    d["hora"] = d.index.hour
    d["dia_semana"] = d.index.dayofweek
    d = d.dropna()
    X = pd.DataFrame({
        "hora_sin": np.sin(2 * np.pi * d["hora"] / 24), "hora_cos": np.cos(2 * np.pi * d["hora"] / 24),
        "dia_semana": d["dia_semana"].astype(float), "fin_semana": (d["dia_semana"] >= 5).astype(float),
        "lag1": d["lag1"], "lag2": d["lag2"], "lag3": d["lag3"], "lag24": d["lag24"],
        "volumen": d["volumen"], "abastecimiento": d["abastecimiento"]})[c.FEATURES].reset_index(drop=True)
    r = entrenar_modelos(X, d["y"].to_numpy(), d["base"].to_numpy())
    r["n"] = len(X)
    return r


# ---------------------------------------------------------------- graficos
def graficos(df, X, y, base, r, casos, i0, elegido):
    cortes = r["cortes"]
    ts = df["timestamp"].iloc[24:].reset_index(drop=True)
    pr = cortes["prueba"]
    # 1) consumo real vs predicho (ultimos 7 dias de prueba)
    s = slice(pr.start, min(pr.start + 168, pr.stop))
    fig, ax = plt.subplots(figsize=(12, 4.5))
    ax.plot(ts[s], y[s], color=COLORES["real"], lw=2.4, label="Real (sintético)")
    ax.plot(ts[s], base[s], color=COLORES["baseline"], lw=1.4, ls="--", label="Baseline (media 24 h)")
    for m in NOMBRES:
        ax.plot(ts[s], r["pred"][m][s], color=COLORES[m], lw=1.4, label=NOMBRES[m])
    ax.set_title("Consumo horario: real vs predicho (primeros 7 días del conjunto de prueba)")
    ax.set_ylabel("Consumo (L/h)"); ax.grid(alpha=.3); ax.legend(ncol=3, fontsize=9)
    fig.autofmt_xdate(); fig.tight_layout(); fig.savefig(RES / "consumo_real_vs_predicho.png", dpi=130); plt.close(fig)
    # 2) barras MAE / RMSE
    fig, axs = plt.subplots(1, 2, figsize=(11, 4.2))
    cat = ["baseline"] + list(NOMBRES)
    etq = ["Baseline"] + list(NOMBRES.values())
    for ax, met in zip(axs, ["mae", "rmse"]):
        vals = [r["metricas"][m]["prueba"][met] for m in cat]
        b = ax.bar(etq, vals, color=[COLORES[m] for m in cat])
        ax.bar_label(b, fmt="%.1f"); ax.set_title(f"{met.upper()} en prueba (L/h)")
        ax.tick_params(axis="x", rotation=15); ax.grid(axis="y", alpha=.3)
    fig.suptitle("Error del consumo de la hora siguiente: modelos vs baseline")
    fig.tight_layout(); fig.savefig(RES / "error_modelos_vs_baseline.png", dpi=130); plt.close(fig)
    # 3) tiempo al vaciado
    if casos:
        fig, ax = plt.subplots(figsize=(12, 4.5))
        x = [k["t0"] for k in casos]
        ax.plot(x, [k["k_real"] for k in casos], color=COLORES["real"], lw=2.6, label="Real (retrospectivo)")
        ax.plot(x, [k["t_ref"] for k in casos], color=COLORES["baseline"], lw=1.6, ls="--", label="Baseline (ec. 5)")
        for m in NOMBRES:
            ax.plot(x, [k[m] for k in casos], color=COLORES[m], lw=1.4, label="ML " + NOMBRES[m])
        ax.set_title("Tiempo al vaciado en el conjunto de prueba (horas hasta V_min = 10 %)")
        ax.set_ylabel("Horas"); ax.grid(alpha=.3); ax.legend(ncol=3, fontsize=9)
        fig.autofmt_xdate(); fig.tight_layout(); fig.savefig(RES / "tiempo_vaciado_real_baseline_ml.png", dpi=130); plt.close(fig)
    # 4) perfil horario medio
    d = df.copy(); d["hora"] = d["timestamp"].dt.hour; d["fs"] = d["timestamp"].dt.dayofweek >= 5
    p = d.groupby(["fs", "hora"])["consumo"].mean().unstack(0)
    fig, ax = plt.subplots(figsize=(10, 4.2))
    ax.plot(p.index, p[False], color="#2E86DE", lw=2.4, marker="o", label="Día de semana")
    ax.plot(p.index, p[True], color="#F39C12", lw=2.4, marker="s", label="Fin de semana")
    ax.set_title("Perfil horario medio de consumo (dataset sintético)")
    ax.set_xlabel("Hora del día"); ax.set_ylabel("L/h"); ax.set_xticks(range(0, 24, 2))
    ax.grid(alpha=.3); ax.legend(); fig.tight_layout(); fig.savefig(RES / "perfil_horario_consumo.png", dpi=130); plt.close(fig)
    # 5) importancia de variables
    fig, axs = plt.subplots(1, 3, figsize=(14, 4.2))
    lin = r["modelos"]["lineal"]
    imp = {"lineal": np.abs(lin.coef_) * X.iloc[cortes["entrenamiento"]].std().to_numpy(),
           "random_forest": r["modelos"]["random_forest"].feature_importances_,
           "gradient_boosting": r["modelos"]["gradient_boosting"].feature_importances_}
    tit = {"lineal": "Lineal: |coef| × desv. est.", "random_forest": "Random Forest",
           "gradient_boosting": "Gradient Boosting"}
    for ax, m in zip(axs, NOMBRES):
        v = np.array(imp[m]); v = v / v.sum()
        ax.barh(c.FEATURES[::-1], v[::-1], color=COLORES[m]); ax.set_title(tit[m])
        ax.set_xlabel("Importancia relativa"); ax.grid(axis="x", alpha=.3)
    fig.suptitle("Importancia de variables"); fig.tight_layout()
    fig.savefig(RES / "importancia_variables.png", dpi=130); plt.close(fig)


# ---------------------------------------------------------------- principal
def main():
    df, meta, X, y, base = preparar_sintetico()
    r = entrenar_modelos(X, y, base)
    cortes = r["cortes"]
    lin = r["modelos"]["lineal"]
    lineal_d = {"intercepto": float(lin.intercept_), "coeficientes": [float(v) for v in lin.coef_]}
    dicts = {m: a_dict(m, r["modelos"][m], lineal_d) for m in NOMBRES}
    elegido, supera = elegir(r["metricas"])

    i_ini = 24 + cortes["prueba"].start
    casos = evaluar_tiempo_vaciado(df, dicts, i_ini)
    tiempo = resumen_tiempo(casos, list(NOMBRES))
    graficos(df, X, y, base, r, casos, i_ini, elegido)

    pub = entrenar_publico()
    res = {"sintetico": {"filas_modelo": len(X), "tamano": {k: s.stop - s.start for k, s in cortes.items()},
                         "hiperparametros": r["params"], "consumo": r["metricas"],
                         "tiempo_vaciado_prueba": tiempo, "elegido": elegido,
                         "supera_baseline": supera, "unidades_consumo": "L/h"}}
    if pub:
        res["publico"] = {"filas_modelo": pub["n"], "consumo": pub["metricas"],
                          "hiperparametros": pub["params"], "unidades_consumo": "% del tanque por hora"}
    if tiempo:
        res["sintetico"]["supera_baseline_tiempo"] = bool(
            tiempo[elegido + "_mae_h"] < tiempo["baseline_mae_h"])
    (RES / "metricas.json").write_text(json.dumps(res, indent=2, ensure_ascii=False), encoding="utf-8")

    # Guardar para exportar.py (sin sklearn en el JSON, pero el joblib guarda el estado)
    joblib.dump({"dicts": dicts, "elegido": elegido, "supera": supera, "res": res,
                 "X_prueba": X.iloc[cortes["prueba"]], "y_prueba": y[cortes["prueba"]],
                 "pred_prueba": {m: r["pred"][m][cortes["prueba"]] for m in NOMBRES},
                 "casos": casos, "i_ini": i_ini, "meta": meta}, RES / "_entrenados.joblib")
    escribir_md(res, casos)
    # Consola
    print("== SINTETICO (L/h) ==")
    for m in ["baseline"] + list(NOMBRES):
        v, p = r["metricas"][m]["validacion"], r["metricas"][m]["prueba"]
        print(f"{m:18s} val MAE {v['mae']:.2f} RMSE {v['rmse']:.2f} R2 {v['r2']:.3f} | "
              f"prueba MAE {p['mae']:.2f} RMSE {p['rmse']:.2f} R2 {p['r2']:.3f}")
    print("Tiempo al vaciado:", json.dumps(tiempo))
    print("Elegido:", elegido, "| supera baseline (consumo, val):", supera)
    if pub:
        print("== PUBLICO (% tanque/h) ==", pub["n"], "filas")
        for m in ["baseline"] + list(NOMBRES):
            p = pub["metricas"][m]["prueba"]
            print(f"{m:18s} prueba MAE {p['mae']:.3f} RMSE {p['rmse']:.3f} R2 {p['r2']:.3f}")


def fila(nombre, m):
    v, p = m["validacion"], m["prueba"]
    return (f"| {nombre} | {v['mae']:.2f} | {v['rmse']:.2f} | {v['r2']:.3f} | "
            f"{p['mae']:.2f} | {p['rmse']:.2f} | {p['r2']:.3f} |")


def escribir_md(res, casos):
    s = res["sintetico"]
    L = ["# Resultados del entrenamiento (datos SINTÉTICOS)", "",
         "Dataset: `datos/sintetico.csv` (sintético, no son mediciones reales). Partición cronológica 70/15/15 "
         f"({s['tamano']['entrenamiento']}/{s['tamano']['validacion']}/{s['tamano']['prueba']} filas). "
         "Objetivo: consumo de la hora siguiente (L/h).", "",
         "## Consumo de la hora siguiente (L/h)", "",
         "| Modelo | MAE val | RMSE val | R² val | MAE prueba | RMSE prueba | R² prueba |",
         "|---|---|---|---|---|---|---|",
         fila("Baseline (media 24 h)", s["consumo"]["baseline"])]
    L += [fila(NOMBRES[m], s["consumo"][m]) for m in NOMBRES]
    L += ["", f"**Modelo elegido:** {NOMBRES[s['elegido']]} (menor MAE de validación"
          + (" y supera al baseline)." if s["supera_baseline"] else "; NO supera al baseline).")]
    t = s["tiempo_vaciado_prueba"]
    if t:
        L += ["", "## Tiempo al vaciado en el conjunto de prueba (MAE en horas)", "",
              f"Casos con vaciado real dentro de 168 h: {t['n_casos']}. "
              "Supuesto: el horario de abastecimiento (y los cortes) se conocen de antemano.", "",
              "| Método | MAE (h) |", "|---|---|",
              f"| Baseline, ec. (5) | {t['baseline_mae_h']:.2f} |"]
        L += [f"| ML ec. (6), {NOMBRES[m]} | {t[m + '_mae_h']:.2f} |" for m in NOMBRES]
        L += ["", f"El ML del modelo elegido {'supera' if s['supera_baseline_tiempo'] else 'NO supera'} "
              "al baseline en tiempo al vaciado."]
    L += ["", "## Hiperparámetros elegidos (TimeSeriesSplit, 5 particiones)", ""]
    L += [f"- {NOMBRES[m]}: `{s['hiperparametros'][m]}`" for m in NOMBRES]
    L += ["", "Gráficos: ver los PNG de esta carpeta."]
    (RES / "resumen.md").write_text("\n".join(L), encoding="utf-8")
    p = res.get("publico")
    if p:
        C = ["# Comparación sintético vs público", "",
             "Los errores no son comparables en valor absoluto (L/h vs % del tanque/h); se compara la "
             "mejora relativa frente al baseline.", "",
             "| Dataset | Modelo | MAE prueba | MAE baseline prueba | Mejora vs baseline |", "|---|---|---|---|---|"]
        for nom, d, u in [("Sintético", s, "L/h"), ("Público (Mendeley, Tanque 1)", p, "% tanque/h")]:
            mb = d["consumo"]["baseline"]["prueba"]["mae"]
            for m in NOMBRES:
                mm = d["consumo"][m]["prueba"]["mae"]
                C.append(f"| {nom} ({u}) | {NOMBRES[m]} | {mm:.3f} | {mb:.3f} | {100 * (mb - mm) / mb:+.1f} % |")
        C += ["", f"Filas útiles del público tras exigir rezagos completos: {p['filas_modelo']}.",
              "", "## Cuál se usa para la app", "",
              "Se usa el **sintético**: la app necesita la variable `abastecimiento` por horarios de red "
              "(Cajamarca) y tiempo al vaciado con V_min, cosas que el público no tiene (su tanque se llena con "
              "bomba desde una cisterna, sin horario de red, y no trae volumen en litros). "]
        mejor_pub = min(NOMBRES, key=lambda m: p["consumo"][m]["prueba"]["mae"])
        sup = p["consumo"][mejor_pub]["prueba"]["mae"] < p["consumo"]["baseline"]["prueba"]["mae"]
        C += ["Resultado en el público: " + ("el mejor modelo supera al baseline." if sup else
              "NINGÚN modelo supera al baseline en prueba (pocas filas útiles con rezagos completos, "
              "datos con huecos, consumo derivado de bajadas de nivel y sin variable de abastecimiento real). "
              "Es una limitación del dataset.")]
        (RES / "comparacion_datasets.md").write_text("\n".join(C), encoding="utf-8")


if __name__ == "__main__":
    main()
