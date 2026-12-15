# Исползованые алгоритмы шифрования

## Блочные
|Название|Размеры ключа    |Размер блока|Раунды|Скорость|Алгоритм     |
|--------|-----------------|:----------:|:----:|--------|-------------|
|MAGENTA |128, 192, 256 бит|128 бит     |6/6/8 |Скорость|Сеть Фейстеля|
|Twofish |128, 192, 256 бит|128 бит     |16    |Скорость|Сеть Фейстеля|


## MAGENTA

### Шифрование

Размер блока исходного текста
- 128 бит
- $M=(x_0, ... , x_{15})$

Размер ключа
где $К_1 = (y_0, ... , y_7), K_2 = (y_8, ... , y_{15}), K_3 = (y_{16}, ... , y_{23}), K_4 = (y_{24}, ... , y_{31})$
- 128 бит
  - $K=(K_1, K_2)$
  <table>
  <tr><td>Раунд</td><td>1</td><td>2</td><td>3</td><td>4</td><td>5</td><td>6</td></tr>
  <tr>
    <td>Применяемый ключ</td>
    <td>K<sub>1</sub></td>
    <td>K<sub>1</sub></td>
    <td>K<sub>2</sub></td>
    <td>K<sub>2</sub></td>
    <td>K<sub>1</sub></td>
    <td>K<sub>1</sub></td></tr>
  </table>

- 192 бит
  - $K=(K_1, K_2, K_3)$
  <table>
  <tr><td>Раунд</td><td>1</td><td>2</td><td>3</td><td>4</td><td>5</td><td>6</td></tr>
  <tr>
    <td>Применяемый ключ</td>
    <td>K<sub>1</sub></td>
    <td>K<sub>2</sub></td>
    <td>K<sub>3</sub></td>
    <td>K<sub>3</sub></td>
    <td>K<sub>2</sub></td>
    <td>K<sub>1</sub></td></tr>
  </table>

- 256 бит
  - $K=(K_1, K_2, K_3, K_4)$
  <table>
  <tr><td>Раунд</td><td>1</td><td>2</td><td>3</td><td>4</td><td>5</td><td>6</td><td>7</td><td>8</td></tr>
  <tr>
    <td>Применяемый ключ</td>
    <td>K<sub>1</sub></td>
    <td>K<sub>2</sub></td>
    <td>K<sub>3</sub></td>
    <td>K<sub>4</sub></td>
    <td>K<sub>4</sub></td>
    <td>K<sub>3</sub></td>
    <td>K<sub>2</sub></td>
    <td>K<sub>1</sub></td></tr>
  </table>
