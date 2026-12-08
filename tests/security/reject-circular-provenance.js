export function badCircularProvenance(hash) {
  return {
    page_displayed_result_hash: hash,
    adapter_extracted_result_hash: hash,
  };
}
