"""Wire contract between the Unity simulation and this service.

These models mirror ``Assets/NSWorld/Scripts/Bridge/BridgeContracts.cs`` field for field.
Both sides carry ``schema_version`` so the two can be deployed independently: a service that
receives a version it does not understand should decline to decide rather than guess, and Unity
will fall back to its local AI.
"""

from __future__ import annotations

from typing import List

from pydantic import BaseModel, Field

SCHEMA_VERSION = 1


class NeedObservation(BaseModel):
    need: str
    value: float = Field(ge=0.0, le=1.0, description="1 = satisfied, 0 = critical")
    urgency: float = Field(ge=0.0, description="Weighted deficit; comparable across needs")


class PlaceObservation(BaseModel):
    placeId: str = ""
    type: str = ""
    distance: float = 0.0
    open: bool = True


class AgentObservation(BaseModel):
    schemaVersion: int = SCHEMA_VERSION

    agentId: str
    agentName: str = ""
    archetype: str = ""
    kind: str = "Citizen"

    positionX: float = 0.0
    positionY: float = 0.0
    positionZ: float = 0.0

    day: int = 0
    hourOfDay: float = 0.0
    dayPhase: str = "Morning"
    ambientLight: float = 1.0

    currentGoalId: str = ""
    currentActionName: str = ""

    needs: List[NeedObservation] = Field(default_factory=list)
    nearbyPlaces: List[PlaceObservation] = Field(default_factory=list)
    availableGoalIds: List[str] = Field(default_factory=list)
    nearbyAgentCount: int = 0

    def need(self, name: str, default: float = 1.0) -> float:
        for entry in self.needs:
            if entry.need == name:
                return entry.value
        return default

    def urgency(self, name: str, default: float = 0.0) -> float:
        for entry in self.needs:
            if entry.need == name:
                return entry.urgency
        return default


class AgentDecision(BaseModel):
    schemaVersion: int = SCHEMA_VERSION
    agentId: str
    goalId: str
    confidence: float = Field(default=1.0, ge=0.0, le=1.0)
    rationale: str = ""
    reconsiderInSeconds: float = 0.0


class DecisionRequestBatch(BaseModel):
    schemaVersion: int = SCHEMA_VERSION
    realTimestamp: float = 0.0
    observations: List[AgentObservation] = Field(default_factory=list)


class DecisionResponseBatch(BaseModel):
    schemaVersion: int = SCHEMA_VERSION
    decisions: List[AgentDecision] = Field(default_factory=list)
