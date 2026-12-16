#include "demo.hpp"
#include "cipher_options.hpp"
#include "crypto/context.hpp"
#include <fstream>
#include <iostream>
#include <iterator>
#include <random>
#include <stdexcept>
#include <string>

using namespace crypto;
namespace fs = std::filesystem;
namespace {
Bytes read_file(const fs::path& path) {
    std::ifstream file(path, std::ios::binary);
    if (!file) throw std::runtime_error("Cannot read " + path.string());
    return Bytes(std::istreambuf_iterator<char>(file), {});
}
void write_file(const fs::path& path, const Bytes& bytes) {
    std::ofstream file(path, std::ios::binary);
    file.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    if (!file) throw std::runtime_error("Cannot write " + path.string());
}
Bytes text_bytes(const std::string& text) { return Bytes(text.begin(), text.end()); }
void append_le(Bytes& bytes, std::uint32_t value, unsigned length) {
    for (unsigned i = 0; i < length; ++i) bytes.push_back(static_cast<Byte>(value >> (8 * i)));
}
std::vector<fs::path> create_samples(const fs::path& directory) {
    fs::create_directories(directory);
    std::vector<fs::path> paths;
    auto save = [&](const char* name, const Bytes& bytes) {
        paths.push_back(directory / name); write_file(paths.back(), bytes);
    };
    save("text.txt", text_bytes("Лабораторная работа №1. DES, DEAL и режимы шифрования.\n"));
    save("example.cpp", text_bytes("#include <vector>\nint main() { std::vector<int> values{1, 2, 3}; return values.at(0) - 1; }\n"));
    Bytes image = text_bytes("P6\n16 16\n255\n");
    for (unsigned y = 0; y < 16; ++y)
        for (unsigned x = 0; x < 16; ++x) {
            image.push_back(static_cast<Byte>(x * 17)); image.push_back(static_cast<Byte>(y * 17));
            image.push_back(static_cast<Byte>((x ^ y) * 17));
        }
    save("image.ppm", image);
    // Valid PCM WAV: 8-bit mono, 8 kHz, a short square-wave melody.
    constexpr unsigned samples = 1600;
    Bytes audio = text_bytes("RIFF"); append_le(audio, 36 + samples, 4);
    auto tag = text_bytes("WAVEfmt "); audio.insert(audio.end(), tag.begin(), tag.end());
    append_le(audio, 16, 4); append_le(audio, 1, 2); append_le(audio, 1, 2);
    append_le(audio, 8000, 4); append_le(audio, 8000, 4); append_le(audio, 1, 2); append_le(audio, 8, 2);
    tag = text_bytes("data"); audio.insert(audio.end(), tag.begin(), tag.end()); append_le(audio, samples, 4);
    for (unsigned i = 0; i < samples; ++i) audio.push_back((i / (i < 800 ? 9 : 6)) % 2 ? 160 : 96);
    save("melody.wav", audio);
    // Valid uncompressed YUV4MPEG2 video: 2 frames, 16x16, 4:2:0, 2 fps.
    Bytes video = text_bytes("YUV4MPEG2 W16 H16 F2:1 Ip A1:1 C420jpeg\n");
    for (unsigned frame = 0; frame < 2; ++frame) {
        tag = text_bytes("FRAME\n"); video.insert(video.end(), tag.begin(), tag.end());
        for (unsigned i = 0; i < 256; ++i) video.push_back(static_cast<Byte>(16 + (i + frame * 64) % 220));
        video.insert(video.end(), 128, 128);
    }
    save("video.y4m", video);
    return paths;
}
}

void app::run_demo(const fs::path& base) {
    const auto directory = base / ("run-" + to_hex(random_bytes(6)));
    const auto samples = create_samples(directory / "originals");
    std::ofstream report(directory / "results.csv");
    if (!report) throw std::runtime_error("Cannot create demo report");
    report << "algorithm,key_bytes,mode,padding,input,bytes,status\n";
    std::mt19937 generator(2526);
    Bytes plain(1027);
    for (auto& b : plain) b = static_cast<Byte>(generator() & 255);
    plain.back() = 0; // Zeros must preserve actual trailing zero bytes.
    std::size_t memory_checks = 0, file_checks = 0;
    for (const auto key_size : {8U, 16U, 24U, 32U}) {
        const std::string algorithm = key_size == 8 ? "DES" : "DEAL";
        Bytes key(key_size);
        for (auto& b : key) b = static_cast<Byte>(generator() & 255);
        const std::size_t block = key_size == 8 ? 8 : 16;
        for (std::size_t m = 0; m < MODES.size(); ++m) {
            const auto mode = static_cast<CipherMode>(m);
            Bytes delta = random_bytes(block); delta.back() |= 1;
            std::vector<ModeArgument> options{WorkerCount{4}};
            if (mode == CipherMode::RandomDelta) options.push_back(Delta{delta});
            for (std::size_t p = 0; p < PADDINGS.size(); ++p) {
                const auto padding = static_cast<PaddingMode>(p);
                CipherContext context(make_cipher(algorithm), key, mode, padding, options);
                Bytes encrypted, restored;
                context.encrypt(plain, encrypted).get();
                context.decrypt(encrypted, restored, plain.size()).get();
                if (restored != plain) throw std::runtime_error("Memory round-trip failed");
                ++memory_checks;
                report << algorithm << ',' << key_size << ',' << MODES[m] << ',' << PADDINGS[p]
                       << ",random-bytes," << plain.size() << ",OK\n";
                // All file types and modes for DES and DEAL-128; all key sizes/paddings above.
                if (padding == PaddingMode::PKCS7 && key_size <= 16) {
                    auto destination = directory / (algorithm + "-" + MODES[m]);
                    fs::create_directories(destination);
                    std::ofstream parameters(destination / "parameters.txt");
                    parameters << "algorithm=" << algorithm << "\nmode=" << MODES[m] << "\npadding=PKCS7"
                               << "\nkey=" << to_hex(key) << "\niv=" << to_hex(context.iv()) << "\ndelta="
                               << (mode == CipherMode::RandomDelta ? to_hex(delta) : "") << '\n';
                    for (const auto& source : samples) {
                        auto cipher_path = destination / (source.filename().string() + ".enc");
                        auto restored_path = destination / (source.filename().string() + ".restored");
                        context.encrypt(source, cipher_path).get();
                        context.decrypt(cipher_path, restored_path).get();
                        if (read_file(source) != read_file(restored_path)) throw std::runtime_error("File round-trip failed");
                        ++file_checks;
                        report << algorithm << ',' << key_size << ',' << MODES[m] << ",PKCS7,"
                               << source.filename().string() << ',' << fs::file_size(source) << ",OK\n";
                    }
                }
            }
            std::cout << algorithm << '-' << key_size * 8 << ' ' << MODES[m] << ": OK\n";
        }
    }
    std::cout << "Passed: " << memory_checks << " byte-array checks, " << file_checks << " file checks.\n"
              << "Results: " << fs::absolute(directory) << '\n';
}
