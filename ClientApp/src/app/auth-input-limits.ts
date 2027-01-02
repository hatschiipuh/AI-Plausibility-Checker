// These limits mirror AuthInputLimits of the BusinessService, which enforces them.
export const AUTH_INPUT_LIMITS = {
  maximumEmailCharacters: 254,
  maximumDisplayNameCharacters: 100,
  minimumPasswordCharacters: 8,
  maximumPasswordCharacters: 128,
} as const;
