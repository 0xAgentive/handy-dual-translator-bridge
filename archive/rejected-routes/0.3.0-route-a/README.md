# Rejected Route A identity

`0.3.0-rc.1` is preserved as `REJECTED_PRODUCT_CANDIDATE_ROUTE_A`.

Authoritative immutable donor: `Handy-Dual-Translator-Bridge-0.3.0-rc.1-Source.zip`, SHA-256 `8725298ad6ea58c494b3608de37aca445a6d62e9c291acabb4cd0abdaefdd4e1`, contained in Product Goal Handoff v2.0.0.

Policy/security identities before the 0.4 migration:

- root `AGENTS.md`: `4cfa8e4ce6b84b31870a70997b254ae7d72615ad30e98ef396e4ee7f8c86979c`
- extension web-provider `AGENTS.md`: `785983a0f43d9a6c6443203c8fd9486399a01dd11baf4fca7096c0aa1445039d`
- `tests/security/scan-source.ps1`: `b2d21c094ccb2c415a0aea72c92c38245070bf6f1ec11ef55c73159e0b8dc889`

Rejected production files:

- `content_script.js`: `ccf5f7f64a2573767b4d41f8a9b647f68aab155052d24b3b0693788fe9a568e5`
- `dom_adapter.js`: `45a2fe1aaefacb928b6ccecf0e7a79fb8186f08f8049c999f433f848b4bbaed9`
- `page_bridge.js`: `db7886c8e75f7198d8525563862d322abbc16efb9662bc29ce02b04f139912c6`
- `tab_manager.js`: `953289d5c7bd69caaa25c51b2c19b949aec8cd575f1f0c2ffa521f6b0bf6f78d`
- `url_state_transport.js`: `c942fa9472a4f6cb41ea939fbc8e6e1a3ee36273ba4f3615788ff22814337dc6`
- `witness_reader.js`: `e071f44ea28a8ea14d455bbaa6370aa96a1c26f280201f3f39613ce21457ff76`

Observed evidence: direct isolated/headless URL-state spike `5/5`, active extension tab `5/5`, inactive headless `0/5`, inactive headed `0/5`. These results are historical evidence, not 0.4 production acceptance.
