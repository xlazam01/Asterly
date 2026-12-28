# The engine is a UI-free, deterministic library

All planning decisions come from one library (`Planner.Engine`, net8.0) that takes plain objects (Rig, Site, Projects, Conditions snapshot, a Night) and returns the same Plan for the same inputs. It works in UTC only, never fetches weather or reads files, and never reads tier or capability settings. Time zones, weather fetching, file loading and feature gating live in the app, CLI and export layers.

Alternatives were an engine that loads its own data and talks to the weather service, or one that knows about free and paid features. Both would make golden tests against Astropy output unreliable and let a view change a recommendation, which the Basic and Pro views must never do. The NINA plugin package targets net8.0-windows, so keeping the engine on net8.0 also leaves room to share it later.
