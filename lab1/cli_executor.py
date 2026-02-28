import argparse

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input-file", required=True, help="")
    parser.add_argument("--output-file", required=True, help="")

    args = parser.parse_args()


if __name__ == "__main__":
    main()