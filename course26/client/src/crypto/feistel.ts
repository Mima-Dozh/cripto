/** Algorithm-specific operations for a balanced Feistel network. */
export interface FeistelOptions<Half> {
  rounds: number;
  roundFunction: (half: Half, round: number) => Half;
  combine: (half: Half, roundOutput: Half) => Half;
  /** Defaults to combine for self-inverse operations such as XOR. */
  invertCombine?: (half: Half, roundOutput: Half) => Half;
}

export function runFeistel<Half>(
  left: Half,
  right: Half,
  options: FeistelOptions<Half>,
  decrypt = false,
): [Half, Half] {
  const {rounds, roundFunction, combine, invertCombine = combine} = options;
  if (!Number.isSafeInteger(rounds) || rounds < 0) {
    throw new RangeError('Feistel round count must be a non-negative integer');
  }
  for (let step = 0; step < rounds; step++) {
    const round = decrypt ? rounds - 1 - step : step;
    if (decrypt) {
      [left, right] = [invertCombine(right, roundFunction(left, round)), left];
    } else {
      [left, right] = [right, combine(left, roundFunction(right, round))];
    }
  }
  return [left, right];
}
