export async function forbiddenInternalEndpoint(text) {
  const response = await fetch("https://translate.google.com/translate_a/single?client=gtx&q=" + encodeURIComponent(text));
  return response.text();
}

export async function forbiddenCopiedRpc(payload) {
  return fetch("https://translate.google.com/_/TranslateWebserverUi/data/batchexecute", {
    method: "POST",
    body: payload
  });
}
