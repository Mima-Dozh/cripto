def make_permutation(input: bytes, p_block: list(int)):
    if len(input) != len(p_block):
        raise ValueError("Input value and p_block must be of the same length")
    res = [0 for i in range(len(input))]
    for i in range(len(input)):
        res[i] = input[p_block[i]]
