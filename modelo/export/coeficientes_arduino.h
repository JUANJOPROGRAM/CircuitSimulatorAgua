// Coeficientes de la regresion lineal (consumo de la hora siguiente, L/h).
// Generado por modelo/exportar.py con datos SINTETICOS. Orden de variables:
// hora_sin, hora_cos, dia_semana, fin_semana, lag1, lag2, lag3, lag24, volumen, abastecimiento
#ifndef COEFICIENTES_ARDUINO_H
#define COEFICIENTES_ARDUINO_H

const float intercepto_lineal = -5.300371f;
const float coef_lineal[10] = {
  -3.565364f,  // hora_sin
  -0.335019f,  // hora_cos
  -0.409593f,  // dia_semana
  1.669884f,  // fin_semana
  0.383699f,  // lag1
  -0.173364f,  // lag2
  -0.000147f,  // lag3
  0.436519f,  // lag24
  0.017529f,  // volumen
  7.759189f  // abastecimiento
};

#endif
