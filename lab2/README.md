
## Сборка и запуск

Требуются CMake 3.16+, C++17 и заголовки Boost. При установленном Boost:

```sh
cd /Users/dima-mozhaev/Documents/cripto/lab2
cmake -S . -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build --parallel
ctest --test-dir build --output-on-failure
./build/lab2 demo
```
