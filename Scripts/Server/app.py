from __future__ import annotations

import os
from typing import Any, Dict, List, Optional, Tuple

import chromadb
from chromadb.config import Settings
from fastapi import FastAPI
from pydantic import BaseModel, Field


# ============================================================
# Config
# ============================================================

DB_DIR = os.path.join(os.path.dirname(__file__), "chroma_db")

HOSPITALS_COLLECTION = "trec_hospitals"
RULES_COLLECTION = "trec_rules"


# ============================================================
# App + Chroma
# ============================================================

app = FastAPI(title="Local RAG Server (Lists Only)")

client = chromadb.PersistentClient(
    path=DB_DIR,
    settings=Settings(anonymized_telemetry=False),
)

hospitals_col = client.get_or_create_collection(name=HOSPITALS_COLLECTION)
rules_col = client.get_or_create_collection(name=RULES_COLLECTION)


# ============================================================
# Models (Hospitals)
# ============================================================

class LocationOut(BaseModel):
    lat: Optional[float] = None
    lon: Optional[float] = None


class TraumaRotationOut(BaseModel):
    group: str = ""
    rule: str = ""


class HospitalOut(BaseModel):
    hospital_id: str
    name: str
    trauma_level: int                 # use -1 for None/non-trauma
    location: LocationOut
    trauma_rotation: Optional[TraumaRotationOut] = None
    capabilities: List[str] = Field(default_factory=list)
    region: int = -1
    state: str = ""
    city: str = ""
    ems_agency: str = ""


class HospitalsListResponse(BaseModel):
    hospitals: List[HospitalOut]


# ============================================================
# Models (Injuries)
# ============================================================

class InjuryOut(BaseModel):
    rule_id: str
    priority: str = ""
    priority_rank: int = -1
    population: str = ""
    category: str = ""
    criteria_text: str = ""
    tags: List[str] = []
    severity: str = ""
    frequency_weight: int = -1
    minimum_hospital_capability_requirement: str = ""


class InjuriesListResponse(BaseModel):
    injuries: List[InjuryOut]


# ============================================================
# Helpers
# ============================================================

def _to_int(v: Any, default: int = -1) -> int:
    try:
        if v is None:
            return default
        if isinstance(v, bool):
            return default
        if isinstance(v, int):
            return v
        s = str(v).strip().lower()
        if s in ["", "none", "null", "n/a", "non-trauma", "non trauma", "no trauma"]:
            return -1
        s = s.replace("level", "").replace("lvl", "").strip()
        return int(s)
    except Exception:
        return default

def _to_float(v: Any) -> Optional[float]:
    try:
        if v is None or v == "":
            return None
        return float(v)
    except Exception:
        return None

def _split_csv(s: Any) -> List[str]:
    if not s:
        return []
    if isinstance(s, list):
        return [str(x).strip() for x in s if str(x).strip()]
    s = str(s).strip()
    if not s:
        return []
    return [p.strip() for p in s.split(",") if p.strip()]


# ============================================================
# Endpoints (Lists Only)
# ============================================================

@app.get("/health")
def health():
    return {
        "ok": True,
        "counts": {
            "hospitals": hospitals_col.count(),
            "rules": rules_col.count(),
        }
    }


@app.get("/hospitals/list", response_model=HospitalsListResponse)
def hospitals_list():
    res = hospitals_col.get(include=["metadatas"])
    metas = res.get("metadatas") or []

    out: List[HospitalOut] = []

    for meta in metas:
        meta = meta or {}

        hospital_id = str(meta.get("hospital_id") or "").strip()
        name = str(meta.get("name") or "").strip()
        city = str(meta.get("city") or "").strip()
        ems_agency = str(meta.get("ems_agency") or "").strip()
        if not hospital_id or not name:
            continue

        trauma_level = _to_int(meta.get("trauma_level"), -1)

        lat = _to_float(meta.get("lat"))
        lon = _to_float(meta.get("lon"))
        location = LocationOut(lat=lat, lon=lon)

        rot_group = str(meta.get("rotation_group") or "").strip()
        rot_rule = str(meta.get("rotation_rule") or "").strip()
        trauma_rotation = None
        if rot_group or rot_rule:
            trauma_rotation = TraumaRotationOut(group=rot_group, rule=rot_rule)

        capabilities = _split_csv(meta.get("capabilities_csv"))

        region = _to_int(meta.get("region"), -1)
        state = str(meta.get("state") or "").strip()

        out.append(HospitalOut(
            hospital_id=hospital_id,
            name=name,
            trauma_level=trauma_level,
            location=location,
            trauma_rotation=trauma_rotation,
            capabilities=capabilities,
            region=region,
            state=state,
            city=city,
            ems_agency=ems_agency
        ))

    return {"hospitals": out}


@app.get("/injuries/list", response_model=InjuriesListResponse)
def injuries_list():
    res = rules_col.get(include=["documents", "metadatas"])
    docs = res.get("documents") or []
    metas = res.get("metadatas") or []

    out: List[InjuryOut] = []

    for doc, meta in zip(docs, metas):
        meta = meta or {}

        rule_id = str(meta.get("rule_id") or "").strip()
        if not rule_id:
            continue

        tags = _split_csv(meta.get("tags_csv"))
        criteria_text = str(meta.get("criteria_text") or doc or "").strip()

        out.append(InjuryOut(
            rule_id=rule_id,
            priority=str(meta.get("priority") or "").strip(),
            priority_rank=_to_int(meta.get("priority_rank"), -1),
            population=str(meta.get("population") or "").strip(),
            category=str(meta.get("category") or "").strip(),
            criteria_text=criteria_text,
            tags=tags,
            severity=str(meta.get("severity") or "").strip(),
            frequency_weight=_to_int(meta.get("frequency_weight"), -1),

            # IMPORTANT: your ingest stores "min_capability"
            minimum_hospital_capability_requirement=str(meta.get("min_capability") or "").strip(),
        ))

    return {"injuries": out}

@app.get("/debug/hospitals/meta_one")
def debug_hospital_meta_one():
    res = hospitals_col.get(include=["metadatas"], limit=1)
    metas = res.get("metadatas") or []
    return metas[0] if metas else {}
