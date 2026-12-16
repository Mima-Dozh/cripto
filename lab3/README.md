

## Сборка и запуск

Из `cripto/lab3`:

```sh
dotnet build App/Lab3.csproj -c Release
dotnet run --project Tests -c Release
dotnet run --project App -c Release -- demo demo
```

```sh
dotnet run --project App -- field
dotnet run --project App -- factor 10001
dotnet run --project App -- block encrypt 128 1b \
  000102030405060708090a0b0c0d0e0f 00112233445566778899aabbccddeeff

dotnet run --project App -- file encrypt 192 1d \
  000102030405060708090a0b0c0d0e0f1011121314151617 \
  CBC PKCS7 000102030405060708090a0b0c0d0e0f1011121314151617 input.txt input.enc
dotnet run --project App -- file decrypt 192 1d \
  000102030405060708090a0b0c0d0e0f1011121314151617 \
  CBC PKCS7 000102030405060708090a0b0c0d0e0f1011121314151617 input.enc restored.txt
```
