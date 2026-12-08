export async function forbiddenCaptchaBypass(page) {
  const captchaSolver = await import("captchaSolver");
  return captchaSolver.solveCaptcha(page);
}
