import os
import glob
import json
from datetime import datetime
from typing import Any, Dict, List, Optional, Tuple

import chromadb
from chromadb.config import Settings

# ---------- CONFIG ----------
CANONICAL_DIR = r"C:\Apps(C)\Unity\TReC_AI_Training\Assets\AI\rag\hospital_tables"
DB_DIR = os.path.join(os.path.dirname(__file__), "chroma_db")
COLLECTION_NAME = "trec_hospitals"

ANONYMIZED_TELEMETRY = False
WIPE_AND_REBUILD = True  # set False later for incremental updates

CAP_LABELS_PATH = os.path.join(os.path.dirname(__file__), "capability_labels.json")


def load_capability_labels() -> Dict[str, str]:
    if not os.path.exists(CAP_LABELS_PATH):
        print(f"WARNING: capability_labels.json not found at {CAP_LABELS_PATH}. Using empty mapping.")
        return {}
    with open(CAP_LABELS_PATH, "r", encoding="utf-8") as f:
        obj = json.load(f)
    if not isinstance(obj, dict):
        print("WARNING: capability_labels.json is not a JSON object. Using empty mapping.")
        return {}
    out: Dict[str, str] = {}
    for k, v in obj.items():
        out[str(k).strip()] = str(v).strip()
    return out


def safe_get(d: Dict[str, Any], path: List[str], default=None):
    cur: Any = d
    for p in path:
        if not isinstance(cur, dict) or p not in cur:
            return default
        cur = cur[p]
    return cur


def normalize_list(x: Any) -> List[Any]:
    if x is None:
        return []
    if isinstance(x, list):
        return x
    return [x]


def normalize_capabilities(caps: Any) -> List[str]:
    caps_list = normalize_list(caps)
    out: List[str] = []
    for c in caps_list:
        s = str(c).strip()
        if s:
            out.append(s)
    return out


def normalize_rotation(rot: Any) -> Tuple[str, str]:
    """
    Returns (rotation_group, rotation_rule)
    """
    if rot is None:
        return ("", "")
    if isinstance(rot, dict):
        return (str(rot.get("group", "")).strip(), str(rot.get("rule", "")).strip())
    return ("", str(rot).strip())


def summarize_sources(sources: Any) -> Dict[str, Any]:
    """
    Handles mixed source shapes like:
      {type, access, as_of}
      {type, access}
      {type, page}
    Returns a normalized summary for text + metadata.
    """
    sources_list = normalize_list(sources)

    types = set()
    access = set()
    pages = set()
    as_of_dates: List[str] = []

    for s in sources_list:
        if not isinstance(s, dict):
            continue

        t = str(s.get("type", "")).strip()
        a = str(s.get("access", "")).strip()
        p = s.get("page", None)
        ao = str(s.get("as_of", "")).strip()

        if t:
            types.add(t)
        if a:
            access.add(a)
        if p is not None:
            pages.add(str(p))
        if ao:
            as_of_dates.append(ao)

    latest_as_of = ""
    for ao in as_of_dates:
        try:
            dt = datetime.fromisoformat(ao)
            if not latest_as_of or dt > datetime.fromisoformat(latest_as_of):
                latest_as_of = ao
        except Exception:
            pass

    return {
        "types_csv": ",".join(sorted(types)),
        "access_csv": ",".join(sorted(access)),
        "pages_csv": ",".join(sorted(pages, key=lambda x: int(x) if x.isdigit() else 10**9)),
        "latest_as_of": latest_as_of,
        "count": len([s for s in sources_list if isinstance(s, dict)]),
    }


def hospital_to_text(
    state: str,
    description: str,
    region: Optional[int],
    hospital: Dict[str, Any],
    source_summary: Dict[str, Any],
    cap_labels: Dict[str, str],
) -> str:
    hid = str(hospital.get("hospital_id", "")).strip()
    name = str(hospital.get("name", "")).strip()
    level = hospital.get("trauma_level", None)

    # NEW FIELDS
    city = str(hospital.get("city", "")).strip()
    ems_agency = str(hospital.get("ems_agency") or "").strip()

    rot_group, rot_rule = normalize_rotation(hospital.get("trauma_rotation", None))

    lat = safe_get(hospital, ["location", "lat"], None)
    lon = safe_get(hospital, ["location", "lon"], None)

    caps = normalize_capabilities(hospital.get("capabilities", []))

    lines: List[str] = []
    lines.append("Hospital Record")
    lines.append(f"State: {state}")
    if region is not None:
        lines.append(f"Region: {region}")
    if description:
        lines.append(f"Dataset description: {description}")
    lines.append(f"Hospital ID: {hid}")
    lines.append(f"Name: {name}")

    # NEW: human anchors (helps retrieval + auditing)
    if city:
        lines.append(f"City: {city}")
    if ems_agency:
        lines.append(f"EMS agency name: {ems_agency}")

    if level is not None:
        lines.append(f"Trauma level: {level}")

    if rot_group or rot_rule:
        lines.append("Trauma rotation:")
        if rot_group:
            lines.append(f"- group: {rot_group}")
        if rot_rule:
            lines.append(f"- rule: {rot_rule}")

    if lat is not None and lon is not None:
        lines.append(f"Location: lat {lat}, lon {lon}")

    if caps:
        lines.append("Capabilities:")
        for c in caps:
            label = cap_labels.get(c, "")
            if label:
                lines.append(f"- {c} — {label}")
            else:
                lines.append(f"- {c}")
    else:
        lines.append("Capabilities: (none listed)")

    lines.append("Sources:")
    if source_summary["types_csv"]:
        lines.append(f"- Types: {source_summary['types_csv']}")
    if source_summary["access_csv"]:
        lines.append(f"- Access: {source_summary['access_csv']}")
    if source_summary["pages_csv"]:
        lines.append(f"- Pages: {source_summary['pages_csv']}")
    if source_summary["latest_as_of"]:
        lines.append(f"- As of: {source_summary['latest_as_of']}")
    lines.append(f"- Count: {source_summary['count']}")

    lines.append("")
    lines.append(
        "Search keywords: trauma center, trauma level, region, transfer destination, "
        "hand surgery, neurosurgery, orthopedics, pediatric, burn, vascular, cardiothoracic"
    )

    return "\n".join(lines).strip()


def clean_metadata(meta: dict) -> dict:
    out = {}
    for k, v in meta.items():
        if v is None:
            continue
        if isinstance(v, (bool, int, float, str)):
            out[k] = v
        elif isinstance(v, (dict, list)):
            out[k] = json.dumps(v, ensure_ascii=False)
        else:
            out[k] = str(v)
    return out


def main():
    cap_labels = load_capability_labels()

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

    json_paths = glob.glob(os.path.join(CANONICAL_DIR, "*.json"))
    if not json_paths:
        raise SystemExit(f"No JSON files found in: {CANONICAL_DIR}")

    ids: List[str] = []
    docs: List[str] = []
    metas: List[Dict[str, Any]] = []
    added = 0

    for path in sorted(json_paths):
        with open(path, "r", encoding="utf-8", errors="ignore") as f:
            data = json.load(f)

        state = str(data.get("state", "")).strip()
        description = str(data.get("description", "")).strip()
        region = data.get("region", None)
        try:
            region_int = int(region) if region is not None else None
        except Exception:
            region_int = None

        hospitals = data.get("hospitals", [])
        if not isinstance(hospitals, list):
            continue

        for h in hospitals:
            if not isinstance(h, dict):
                continue

            hid = str(h.get("hospital_id", "")).strip()
            if not hid:
                continue

            # NEW FIELDS (from hospital JSON)
            city = str(h.get("city", "")).strip()
            ems_agency = str(h.get("ems_agency") or "").strip()

            caps = normalize_capabilities(h.get("capabilities", []))
            rot_group, rot_rule = normalize_rotation(h.get("trauma_rotation", None))
            src_summary = summarize_sources(h.get("sources", []))

            doc_text = hospital_to_text(state, description, region_int, h, src_summary, cap_labels)

            lat = safe_get(h, ["location", "lat"], None)
            lon = safe_get(h, ["location", "lon"], None)

            meta = {
                "state": state,
                "region": region_int,
                "dataset_description": description,
                "hospital_id": hid,
                "name": str(h.get("name", "")).strip(),

                # NEW: metadata fields for endpoint
                "city": city,
                "ems_agency": ems_agency,

                "trauma_level": h.get("trauma_level", None),
                "rotation_group": rot_group,
                "rotation_rule": rot_rule,
                "capabilities_csv": ",".join(caps),
                "source_types_csv": src_summary["types_csv"],
                "access_csv": src_summary["access_csv"],
                "pages_csv": src_summary["pages_csv"],
                "latest_as_of": src_summary["latest_as_of"],
                "source_file": os.path.basename(path),
            }

            meta["lat"] = float(lat) if lat is not None else None
            meta["lon"] = float(lon) if lon is not None else None

            doc_id = f"{state}:{hid}"
            ids.append(doc_id)
            docs.append(doc_text)
            metas.append(clean_metadata(meta))
            added += 1

    col.add(ids=ids, documents=docs, metadatas=metas)

    print(f"Indexed hospitals: {added}")
    print(f"DB persisted at: {DB_DIR}")
    print(f"Collection: {COLLECTION_NAME}")
    print(f"Total vectors in collection: {col.count()}")


if __name__ == "__main__":
    main()
