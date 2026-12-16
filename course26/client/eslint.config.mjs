import gts from 'gts';

export default [
  {ignores: ['dist/**', 'node_modules/**', 'src/rpc/gen/**']},
  ...gts,
  {
    files: ['**/*.ts'],
    languageOptions: {
      parserOptions: {
        project: './tsconfig.eslint.json',
        tsconfigRootDir: import.meta.dirname,
      },
    },
    rules: {
      curly: ['error', 'all'],
      'one-var': ['error', 'never'],
      '@typescript-eslint/naming-convention': [
        'error',
        {selector: 'function', format: ['camelCase']},
        {selector: 'typeLike', format: ['PascalCase']},
      ],
      'new-cap': ['error', {newIsCap: true, capIsNew: false}],
    },
  },
];
