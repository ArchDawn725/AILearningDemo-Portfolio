import os
import glob
import json
from typing import Any, Dict, List

import chromadb
from chromadb.config import Settings

# ---------- CONFIG ----------
PRIORITY_DIR = r"C:\Apps(C)\Unity\TReC_AI_Training\Assets\AI\rag\priority_tables"
DB_DIR = os.path.join(os.path.dirname(__file__), "chroma_db")
COLLECTION_NAME = "trec_rules"

ANONYMIZED_TELEMETRY = False
WIPE_AND_REBUILD = True


def clean_metadata(meta: Dict[str, Any]) -> Dict[str, Any]:
    cleaned: Dict[str, Any] = {}
    for k, v in meta.items():
        if v is None:
            cleaned[k] = ""
        elif isinstance(v, (bool, int, float, str)):
            cleaned[k] = v
        elif isinstance(v, (dict, list)):
            cleaned[k] = json.dumps(v, ensure_ascii=False)
        else:
            cleaned[k] = str(v)
    return cleaned


def rule_to_text(rule: Dict[str, Any]) -> str:
    src = rule.get("source", {}) if isinstance(rule.get("source", {}), dict) else {}
    tags = rule.get("tags", [])
    if not isinstance(tags, list):
        tags = [str(tags)]

    lines: List[str] = []
    lines.append("TReC Transfer Rule")
    lines.append(f"Rule ID: {str(rule.get('rule_id','')).strip()}")
    lines.append(f"Priority: {rule.get('priority','')}".strip())
    lines.append(f"Priority rank: {rule.get('priority_rank','')}")
    lines.append(f"Population: {str(rule.get('population','')).strip()}")
    lines.append(f"Category: {str(rule.get('category','')).strip()}")
    lines.append(f"Criteria: {str(rule.get('criteria_text','')).strip()}")
    lines.append(f"Severity: {str(rule.get('severity','')).strip()}")
    lines.append(f"Frequency weight: {rule.get('frequency_weight','')}")
    lines.append(f"Minimum hospital capability requirement: {str(rule.get('minimum_hospital_capability_requirement','')).strip()}")
    lines.append(f"Overlay source: {str(rule.get('overlay_source','')).strip()}")

    if tags:
        lines.append("Tags: " + ", ".join([str(t).strip() for t in tags if str(t).strip()]))

    # citation-ish source info (super valuable in RAG answers)
    doc = str(src.get("doc", "")).strip()
    page = src.get("page", "")
    section = str(src.get("section", "")).strip()
    if doc or page or section:
        lines.append("Source reference:")
        if doc:
            lines.append(f"- doc: {doc}")
        if page != "":
            lines.append(f"- page: {page}")
        if section:
            lines.append(f"- section: {section}")

    lines.append("")
    lines.append("Search keywords: priority, criteria, transfer rule, minimum capability, triage")

    return "\n".join(lines).strip()


def main():
    client = chromadb.PersistentClient(
        path=DB_DIR,
        settings=Settings(anonymized_telemetry=ANONYMIZED_TELEMETRY),
    )

    if WIPE_AND_REBUILD:
        try:
            client.delete_collection(COLLECTION_NAME)
        except Exception:
            pass

    col = client.get_or_create_collection(COLLECTION_NAME)

    json_paths = glob.glob(os.path.join(PRIORITY_DIR, "*.json"))
    if not json_paths:
        raise SystemExit(f"No JSON files found in: {PRIORITY_DIR}")

    ids: List[str] = []
    docs: List[str] = []
    metas: List[Dict[str, Any]] = []

    added = 0

    for path in sorted(json_paths):
        print("Reading:", path)
        try:
            with open(path, "r", encoding="utf-8", errors="ignore") as f:
                data = json.load(f)
        except json.JSONDecodeError as e:
            print("\n❌ JSON ERROR in file:", path)
            print(f"   {e}")
            print("\nTip: open that file and jump to the line/column shown.")
            raise

        # Your priority files are a JSON array of rules
        if isinstance(data, dict) and "rules" in data:
            rules = data["rules"]
        else:
            rules = data

        if not isinstance(rules, list):
            continue

        for r in rules:
            if not isinstance(r, dict):
                continue

            rule_id = str(r.get("rule_id", "")).strip()
            if not rule_id:
                continue

            doc_text = rule_to_text(r)

            src = r.get("source", {}) if isinstance(r.get("source", {}), dict) else {}
            tags = r.get("tags", [])
            if not isinstance(tags, list):
                tags = [str(tags)]

            meta = {
                "rule_id": rule_id,
                "priority": str(r.get("priority", "")).strip(),
                "priority_rank": int(r.get("priority_rank")) if r.get("priority_rank") is not None else -1,
                "population": str(r.get("population", "")).strip(),
                "category": str(r.get("category", "")).strip(),
                "severity": str(r.get("severity", "")).strip(),
                "frequency_weight": int(r.get("frequency_weight")) if r.get("frequency_weight") is not None else -1,
                "min_capability": str(r.get("minimum_hospital_capability_requirement", "")).strip(),
                "overlay_source": str(r.get("overlay_source", "")).strip(),
                "tags_csv": ",".join([str(t).strip() for t in tags if str(t).strip()]),
                "source_doc": str(src.get("doc", "")).strip(),
                "source_page": str(src.get("page", "")).strip(),
                "source_section": str(src.get("section", "")).strip(),
                "source_file": os.path.basename(path),
            }

            ids.append(rule_id)
            docs.append(doc_text)
            metas.append(clean_metadata(meta))
            added += 1

    col.add(ids=ids, documents=docs, metadatas=metas)

    print(f"Indexed rules: {added}")
    print(f"DB persisted at: {DB_DIR}")
    print(f"Collection: {COLLECTION_NAME}")
    print(f"Total vectors in collection: {col.count()}")


if __name__ == "__main__":
    main()
