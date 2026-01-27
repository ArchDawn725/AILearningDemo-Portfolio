# AI-Powered Training & Learning Platform (2026)

**Interactive AI Learning System • Unity-Based • Applied LLM Architecture**

*Status:* Demo complete, full project is hidden due to being used in real world job training In Active Development

*Demo video:* https://youtu.be/O0fUZKg8l8A

# **⭐ Project Overview**

This project is a Unity-based AI-assisted learning and training platform designed to simulate real-world decision-making scenarios and provide adaptive guidance, structured feedback, and measurable learning outcomes.

Unlike traditional chatbots or scripted tutorials, this system combines LLM-driven interaction with deterministic evaluation and validation layers, ensuring outputs are reliable, explainable, and safe for learners. The platform is built to support education, workforce training, and simulation-driven learning, with a strong emphasis on correctness, learner trust, and long-term scalability.

This project represents my most mature work in applied AI inside real-time systems.

# **🎯 Design Goals**

*This system was intentionally designed to solve problems common in educational AI:*

-AI responses must be useful, not just fluent

-Feedback must be actionable and measurable

-Learners need structure, not free-form conversation

-AI behavior must be constrained, testable, and safe

-Systems must scale across many scenarios and learners

# **🧠 Learning Experience Summary**
*Interactive Scenario Flow*

Trainee's engage with simulated scenarios presented through a Unity-driven interface. Each session includes:

-A scenario context (role, situation, constraints)

-A conversational AI learning companion

-Real-time prompts, clarifying questions, and explanations

-A structured evaluation phase with feedback and scoring

-AI Learning Companion

### **The AI acts as a guided tutor, not an open-ended chatbot.**

It provides:

-Contextual guidance and clarifications

-Explanations tied directly to learner actions

-Motivational and corrective feedback

-Follow-up questions when answers are incomplete or ambiguous

-Evaluation & Feedback Phase

### **After each scenario:**

-Learner responses are evaluated against explicit criteria

-AI-generated feedback is validated and structured

### **Results include:**

-Numerical scores

-Summarized performance feedback

-Field-level checks

-Clear next-step guidance

# **🧩 Key Features**

-AI-assisted learning companion with structured prompts

-Adaptive feedback and explanation generation

-Deterministic scoring layered over AI output

-Retrieval-Augmented Generation (RAG) using curated domain knowledge

-Role-based conversational flow (learner, scenario, evaluator)

-Persistent learner progress and performance tracking

-Modular scenario definitions for rapid expansion

-Safety-first AI behavior design

# **🏗️ Architecture Overview**

This platform is built as a hybrid AI + deterministic system, not a purely generative one.

### ✔ Hybrid AI / Rules-Based Evaluation

LLMs generate explanations and conversational guidance

**Deterministic logic validates:**

-Required fields

-Critical omissions

-Scoring rules

-Ensures consistency across learners and sessions

### ✔ Retrieval-Augmented Generation (RAG)

-Domain knowledge stored in structured formats

-Relevant context retrieved per scenario

-Prevents hallucination and off-topic responses

-Enables curriculum-aligned guidance

### ✔ State-Driven Conversational Roles

**The system uses explicit roles rather than free-form chat:**

-Scenario Driver — provides context and constraints

-Learning Companion — guides and explains

-Evaluator — assesses responses and produces structured output

**Each role has:**

-Scoped context

-Prompt constraints

-Clear responsibilities

### ✔ Unity-Centric System Design

-All AI logic integrated into Unity-driven flows

-Async request handling

-Clear separation between UI, AI orchestration, and evaluation

-Designed for real-time interaction without blocking or frame spikes

# **🗂️ Key Systems & Components**

## **Grading**

**QuizGradesManager.cs**   *-Hybrid deterministic + LLM grading*

**QuizGrader.cs**   *-Deterministic normalization & scoring logic*

**NarrativeGrader.cs**   *-Structured NLP without ML dependency*

**TutorSaveService.cs**   *-Persistent learning state & resume logic*

## **LLM**

**LLMFeedbackWriter.cs**   *-Fine-tuned feedback with locked correctness*

## **Rag**

**RagContentProvider.cs**   *-Unity <-> backend integration*

## **Scenarios**

**ScenarioBuilder.cs**   *-Complex param generation + difficulty gating*

**WeightedVariableSelector.cs**   *-Adaptive training logic*

## **Core**

**TutorManager.cs**   *-Stateful LLM tutor orchestration*

**CallTrainingManager.cs**   *-End-to-end simulation control (LLM as actor)*

# **🧪 Development Notes**
-Reliability & Safety

-AI outputs are never accepted blindly

-Re-asking strategies used when responses are incomplete

-Deterministic fallbacks prevent invalid results

-Designed for environments where incorrect feedback is unacceptable

-Scalability

-New scenarios added via data definitions

-Curriculum updates do not require system rewrites

-Designed to support large learner populations

-User Experience

-Learners receive clear, structured feedback

-No “AI rambling” or irrelevant responses

-Focused on learning outcomes, not novelty

# *🚧 Why This Project Matters*

### This project demonstrates my ability to:

-Build applied AI systems, not demos

-Integrate LLMs safely into real-time products

-Design learning-focused AI, not just conversational AI

-Balance AI flexibility with deterministic correctness

-Architect systems suitable for education and workforce training

-Work at the intersection of AI, games, and learning platforms

*This is the project most directly aligned with AI-driven education platforms.*

# **📚 Lessons Learned**

-Generative AI must be constrained to be trustworthy

-Evaluation and feedback matter more than conversation quality

-RAG dramatically improves consistency and relevance

-State-driven design is critical for AI reliability

-AI systems benefit from the same architectural discipline as games

-Learning systems must prioritize clarity over creativity

# **🛠️ Tech Stack**

Unity (real-time interactive environment)

C#

Async / event-driven architecture

OpenAI API

Retrieval-Augmented Generation (RAG)

Python RAG server and endpoint retriever

Structured prompt engineering

Deterministic validation & scoring layers
