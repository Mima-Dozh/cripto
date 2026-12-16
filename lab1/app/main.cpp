#include "crypto/context.hpp"
#include "cipher_options.hpp"
#include "demo.hpp"
#include <iostream>
#include <stdexcept>
#include <string>

using namespace crypto;
namespace fs = std::filesystem;
namespace {
CipherMode parse_mode(const std::string& name) {
    for (std::size_t i = 0; i < app::MODES.size(); ++i)
        if (name == app::MODES[i]) return static_cast<CipherMode>(i);
    if (name == "RandomDelta") return CipherMode::RandomDelta;
    throw std::invalid_argument("Mode: ECB, CBC, PCBC, CFB, OFB, CTR or RD");
}
PaddingMode parse_padding(const std::string& name) {
    for (std::size_t i = 0; i < app::PADDINGS.size(); ++i)
        if (name == app::PADDINGS[i]) return static_cast<PaddingMode>(i);
    throw std::invalid_argument("Padding: ZEROS, X923, PKCS7 or ISO10126");
}
void usage() {
    std::cout << "Usage:\n"
        "  lab1 demo [output-directory]\n"
        "  lab1 encrypt|decrypt DES|DEAL MODE PADDING KEY_HEX INPUT OUTPUT [DELTA_HEX]\n"
        "Modes: ECB CBC PCBC CFB OFB CTR RD\nPaddings: ZEROS X923 PKCS7 ISO10126\n"
        "IV is fixed by INITIALIZATION_VECTOR. RD requires DELTA_HEX (block-sized, odd).\n"
        "File format: 16-byte CLAB1 header + ciphertext. Existing output files are rejected.\n";
}
}
int main(int argc, char** argv) {
    try {
        if (argc == 1 || std::string(argv[1]) == "--help") { usage(); return 0; }
        const std::string command = argv[1];
        if (command == "demo") {
            if (argc > 3) throw std::invalid_argument("Too many demo arguments");
            app::run_demo(argc == 3 ? fs::path(argv[2]) : fs::path("demo-output")); return 0;
        }
        if ((command != "encrypt" && command != "decrypt") || (argc != 8 && argc != 9)) {
            usage(); return 1;
        }
        const auto mode = parse_mode(argv[3]);
        std::vector<ModeArgument> options;
        if (mode == CipherMode::RandomDelta) {
            if (argc != 9) throw std::invalid_argument("RD requires an explicit delta");
            options.push_back(Delta{from_hex(argv[8])});
        } else if (argc == 9) throw std::invalid_argument("Delta is only used by RD");
        CipherContext context(app::make_cipher(argv[2]), from_hex(argv[5]), mode, parse_padding(argv[4]),
                              options);
        const fs::path input = argv[6], output = argv[7];
        auto operation = command == "encrypt" ? context.encrypt(input, output) : context.decrypt(input, output);
        operation.get();
        std::cout << "OK: " << output << '\n';
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "Error: " << error.what() << '\n'; return 1;
    }
}
