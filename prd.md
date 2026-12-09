# 📋 PRD — Offline Attendance & Access Control System

**Document Version:** 1.0
**Status:** Draft
**Author:** [Aapka Naam]
**Built By:** AI Agent (implementation)
**Date:** [Aaj ki date]

---

## 1. Overview (Product Kya Hai)

Ek **offline / LAN-based attendance aur door access control system**. Yeh ek local server par chalta hai, biometric/face/card devices se connect hota hai (koi bhi brand), attendance aur door access dono manage karta hai, aur ek web dashboard se poora control deta hai. Internet ki zaroorat nahi — sab kuch local network par.

**Business Model:** Commercial software — har 6 mahine baad license renewal zaroori (offline validation).

---

## 2. Goals & Objectives

| # | Goal | Success Metric |
|---|------|----------------|
| G1 | Har door par koi bhi device (Face/Fingerprint/Card, koi bhi brand) connect ho sake | Minimum 3 device brands supported at launch |
| G2 | Dashboard se device config, connect, aur manage ho | Zero manual device-side config zaroori ho |
| G3 | Din mein multiple punches (10+) correctly process hon | 100% punch accuracy with configurable policy |
| G4 | Employee-wise, door-wise access control | Per-employee per-door permission set ho sake |
| G5 | System internet ke bina chale | Fully offline operation, sirf renewal manual |
| G6 | License 6 mahine baad expire ho, offline validate ho | HWID-bound, tamper-proof license |

---

## 3. Target Users

| User | Role |
|------|------|
| **Admin** | Full access — device config, license, reports, everything |
| **HR / Manager** | Attendance view, reports, employee management (no device config) |
| **Security Guard** | Door access live monitoring, emergency unlock (limited) |

---

## 4. Scope

### ✅ In Scope (Yeh Banana Hai)

- Local server + web dashboard (browser-based)
- Device management: add, connect, config, sync (multi-brand, multi-protocol)
- Employee management: add, enroll (face/fingerprint/card), assign access levels
- Attendance: check-in/check-out, multi-punch policy engine
- Door access control: 3+ doors, per-employee per-door access, time zones
- Real-time monitoring: live punches, door status, alarms
- Reports: attendance, access logs, denied/forced access
- Offline license system: 6-month expiry, HWID binding, renewal
- Audit logs

### ❌ Out of Scope (Abhi Nahi Chahiye)

- Mobile app
- Cloud sync / multi-branch
- Payroll integration
- CCTV integration
- Visitor management
- Internet-based remote access
- Email/SMS alerts (offline system hai)

---

## 5. Functional Requirements

### 5.1 Device Management

| ID | Requirement | Priority |
|----|-------------|----------|
| FR-D1 | Dashboard se naya device add karein (IP, Port, Brand, Protocol) | Must |
| FR-D2 | Device connection test karein — reachable hai ya nahi | Must |
| FR-D3 | Connected device ki info dikhe (model, serial, firmware, users count, logs count) | Must |
| FR-D4 | Device ko door se link karein (Door ↔ Device mapping) | Must |
| FR-D5 | Ek door par alag brand/technology ka device ho sakta hai (Face/Fingerprint/Card) | Must |
| FR-D6 | Device se users pull/push karein (sync) | Must |
| FR-D7 | Device se attendance/access logs fetch karein (manual + scheduled auto-pull) | Must |
| FR-D8 | Device disconnect/down ho to alert dikhe, data device par safe rahe | Must |
| FR-D9 | Naya device brand add karne ke liye "driver" plug-in architecture ho | Should |

### 5.2 Employee Management

| ID | Requirement | Priority |
|----|-------------|----------|
| FR-E1 | Employee add/edit/delete (name, ID, department, shift) | Must |
| FR-E2 | Employee ko device par enroll karein (face/fingerprint/card) — dashboard se trigger | Must |
| FR-E3 | Ek employee ke multiple credentials ho sakte hain (face + card + fingerprint) | Should |
| FR-E4 | Employee ko Access Level assign karein | Must |
| FR-E5 | Employee specific door override (exception) de sakein | Should |

### 5.3 Attendance — Multi-Punch Policy

| ID | Requirement | Priority |
|----|-------------|----------|
| FR-A1 | Har punch alag record ho (employee, time, device, verification type) | Must |
| FR-A2 | Punch Policy configurable ho: **Two-Punch** (first-in/last-out), **Four-Punch**, **Infinite (all punches)** | Must |
| FR-A3 | Infinite policy mein punches ko IN/OUT mein pair karein (alternating) | Must |
| FR-A4 | Total working hours = saare valid IN-OUT pairs ka sum | Must |
| FR-A5 | Duplicate punch window configurable (e.g. 60 sec ke andar dobara punch = ignore) | Must |
| FR-A6 | Incomplete punch handling (last IN ka OUT missing) — policy se set ho (mark incomplete / treat as absent / use shift-end) | Must |
| FR-A7 | Max punches per day limit configurable | Should |
| FR-A8 | Break duration deduct karne ka option (agar break punches defined hon) | Should |
| FR-A9 | Late/early-out/absent/overtime calculate ho | Must |
| FR-A10 | Shift timing configurable (day-wise, holiday calendar) | Must |

### 5.4 Access Control (Doors)

| ID | Requirement | Priority |
|----|-------------|----------|
| FR-AC1 | Door add karein (name, device link, lock type) | Must |
| FR-AC2 | **Time Zone** manage karein (week-day wise hours, holiday calendar) | Must |
| FR-AC3 | **Access Level** banayein = (Doors + Time Zone) ka group | Must |
| FR-AC4 | Employee → Access Level assign karein → device par auto-sync | Must |
| FR-AC5 | Employee-level door override (specific exception, valid_from–valid_to) | Should |
| FR-AC6 | Access grant/deny decision device par locally ho (server down ho to bhi kaam chale) | Must |
| FR-AC7 | Live door status (open/closed/locked/forced) dashboard par | Must |
| FR-AC8 | Denied access event log + alert | Must |
| FR-AC9 | Forced open / held open alarm | Must |
| FR-AC10 | Emergency "Unlock All Doors" button (admin only) | Must |
| FR-AC11 | Anti-passback option (IN ke baad hi OUT) | Could |
| FR-AC12 | Interlock option (ek door khula to doosra na khule) | Could |

### 5.5 License Management (Offline, 6-Month)

| ID | Requirement | Priority |
|----|-------------|----------|
| FR-L1 | License file cryptographically signed ho (RSA/ECDSA) — vendor private key se | Must |
| FR-L2 | License HWID (hardware fingerprint) se bound ho | Must |
| FR-L3 | License mein expiry date ho (6 months) | Must |
| FR-L4 | Validation **fully offline** ho (public key embedded in software) | Must |
| FR-L5 | Clock tamper protection — system clock peeche karne par license invalid ho | Must |
| FR-L6 | Expiry se pehle warning (dashboard banner: "License expires in X days") | Must |
| FR-L7 | Expiry ke baad system restricted mode mein jaye (read-only, data safe) — poora band na ho | Must |
| FR-L8 | Dashboard se "Update License" — naya license file import ho | Must |
| FR-L9 | Renewal request generate ho (HWID ke saath) jo customer vendor ko bheje | Must |
| FR-L10 | License mein feature flags ho (kaunsa module enabled hai) | Should |

### 5.6 Dashboard & Reports

| ID | Requirement | Priority |
|----|-------------|----------|
| FR-R1 | Role-based login (Admin / HR / Guard) | Must |
| FR-R2 | Live punch feed (real-time) | Must |
| FR-R3 | Attendance report: daily/monthly, employee-wise, department-wise | Must |
| FR-R4 | Access log report: door-wise, employee-wise, granted/denied | Must |
| FR-R5 | Export: Excel + PDF | Must |
| FR-R6 | Employee movement timeline (din bhar mein kis door se guzra) | Should |
| FR-R7 | Audit log (kisne kya config change kiya) | Must |

---

## 6. Non-Functional Requirements

| ID | Requirement |
|----|-------------|
| NFR-1 | **100% offline** — internet ke bina poora system chale |
| NFR-2 | LAN par accessible (server IP + port), localhost-only nahi |
| NFR-3 | Server 24/7 chale — background service ke roop mein (auto-restart) |
| NFR-4 | Device disconnect ho to data device par safe rahe, reconnect par sync ho (no data loss) |
| NFR-5 | Dashboard responsive ho (desktop browser priority, mobile browser mein bhi khule) |
| NFR-6 | Real-time events < 2 sec mein dashboard par dikhein |
| NFR-7 | Support **minimum 3 device brands** at launch (e.g. ZKTeco, Hikvision, ek aur) |
| NFR-8 | Support **minimum 3 doors, 100+ employees, 10,000+ punch records** bina slow hue |
| NFR-9 | Database backup/restore ka option ho |
| NFR-10 | Multi-language UI (English + Urdu) — optional but desired |

---

## 7. System Architecture (High Level)

```
┌─────────────────────────────────────────────────────────┐
│                    LOCAL LAN SERVER                      │
│                                                          │
│  ┌──────────────┐   ┌──────────────┐   ┌─────────────┐  │
│  │  Web         │   │  Core        │   │  Device     │  │
│  │  Dashboard   │◄─►│  Backend API │◄─►│  Service    │  │
│  │  (React)     │   │  (REST)      │   │  (DAL)      │  │
│  └──────────────┘   └──────┬───────┘   └──────┬──────┘  │
│                            │                   │         │
│                     ┌──────▼───────┐           │         │
│                     │  PostgreSQL  │           │         │
│                     └──────────────┘           │         │
│                                                │         │
│  ┌─────────────────────────────────────────────▼──────┐ │
│  │  License Validator (offline, public-key verify)     │ │
│  └─────────────────────────────────────────────────────┘ │
└───────────────────────────────┬─────────────────────────┘
                                │ LAN (TCP/IP)
          ┌─────────────────────┼─────────────────────┐
          ▼                     ▼                     ▼
   ┌────────────┐        ┌────────────┐        ┌────────────┐
   │  Door 1    │        │  Door 2    │        │  Door 3    │
   │  Device A  │        │  Device B  │        │  Device C  │
   │  (Face ID) │        │  (Finger)  │        │  (Card)    │
   └────────────┘        └────────────┘        └────────────┘
```

**Key Design Principle:** Device Abstraction Layer (DAL) — har brand/protocol ka alag "driver", core system device-agnostic.

---

## 8. Data Model (High Level Entities)

| Entity | Key Fields |
|--------|-----------|
| **Device** | id, name, brand, ip, port, protocol, model, serial, status, door_id |
| **Door** | id, name, device_id, lock_type, status |
| **Employee** | id, name, emp_code, department, shift_id, access_level_id |
| **Credential** | id, employee_id, type (face/finger/card), device_id, template_ref |
| **TimeZone** | id, name, day-wise start/end, holiday_calendar_id |
| **AccessLevel** | id, name, [door_ids], time_zone_id |
| **AccessOverride** | employee_id, door_id, allowed, valid_from, valid_to |
| **AttendanceLog** | id, employee_id, device_id, punch_time, verification_type, event_type |
| **AttendanceSummary** | id, employee_id, date, first_in, last_out, total_hours, status |
| **DoorEvent** | id, employee_id, door_id, event_time, result (granted/denied/forced/held) |
| **PunchPolicy** | id, type (two/four/infinite), duplicate_window, incomplete_handling |
| **License** | id, hwid, issued_date, expiry_date, features, signature, status |
| **AuditLog** | id, user_id, action, entity, timestamp, details |

---

## 9. User Stories (Key Ones)

1. **As Admin**, main dashboard se naya device add kar ke usko Door 2 se link kar sakoon, taake woh door us device se control ho.
2. **As Admin**, main "Access Level: Manager" banaoon jismein Door 1 + Door 2 shamil hon (9-6 timing), aur usko 3 employees assign karoon — device par auto-sync ho jaye.
3. **As HR**, main ek employee ki monthly attendance dekh sakoon jismein uske 10 punches (IN/OUT pairs) ke saath total working hours calculate hue hon.
4. **As Guard**, main live dashboard par dekh sakoon ke kis door par kis waqt kaun aaya, aur forced-open par alert mile.
5. **As Admin**, jab license expire hone wala ho to mujhe 15 din pehle warning mile, aur main naya license file import kar sakoon.
6. **As Admin**, agar server down ho jaye to bhi door access chalta rahe (device-level cached rights), aur server wapas aane par logs sync ho jayein.

---

## 10. Edge Cases (Handle Karne Zaroori)

| Case | Expected Behavior |
|------|-------------------|
| Server down | Device cached access rights se door khule, logs device mein save hon, server up par sync |
| Employee bhool gaya OUT punch | Policy ke mutabiq mark ho (incomplete/absent/shift-end) |
| Ek din mein 10+ punches | Infinite policy mein sab pairs calculate hon, limit configurable |
| Duplicate punch (10 sec mein 2 baar) | Ignore ho (duplicate window) |
| Device offline | Dashboard par alert, reconnect par auto-sync |
| License expire | Restricted mode (read-only), data safe, renewal prompt |
| System clock peeche kiya | License invalid, tamper log |
| Naya employee, purana device | Dashboard se add → enroll → access level → sync |
| Emergency (fire) | Admin "Unlock All" → sab doors unlock + audit log |
| Forced door open | Real-time alarm + log + dashboard alert |

---

## 11. Acceptance Criteria (Definition of Done)

- [ ] 3 different brand devices (minimum) successfully connect ho ke dashboard par manage hon
- [ ] Ek employee ko 2 doors ka access do, teesre par deny — device par sahi enforce ho
- [ ] Ek din mein 10 punches daal ke correct total hours calculate ho (Infinite policy)
- [ ] Server band kar ke door access test ho (cached rights kaam karein)
- [ ] License file generate ho, HWID bind ho, expire ho, restricted mode aaye, renewal ke baad normal ho
- [ ] Clock 6 mahine peeche kar ke license invalid ho
- [ ] Sab reports Excel/PDF export hon
- [ ] Poora system internet ke bina chale (cable nikaal ke test)

---

## 12. Recommended Tech Stack (Implementation Reference)

| Layer | Choice |
|-------|--------|
| Backend API | ASP.NET Core (.NET 8) |
| Device Service (DAL) | C# Windows Service + official device SDKs |
| Database | PostgreSQL (SQLite for small setups) |
| Frontend | React |
| License | .NET native RSA/ECDSA + HWID fingerprint |

---

## 13. Milestones (Rough Phasing — Reference Only)

| Phase | Deliverable |
|-------|-------------|
| M1 | Core backend + DB + auth + employee management |
| M2 | Device DAL (1 brand) + device management + attendance pull |
| M3 | Multi-punch policy engine + attendance reports |
| M4 | Access control (doors, time zones, access levels) + second brand |
| M5 | License system (offline, HWID, expiry) |
| M6 | Dashboard polish + reports export + edge cases + third brand |
| M7 | Testing (offline, server-down, clock-tamper, multi-punch) + deployment |

---

## 14. Open Questions (Baad Mein Decide Karne Hain)

1. Kaunse 3 device brands pehle support karne hain? (ZKTeco + Hikvision + ?)
2. Minimum hardware spec for server? (mini-PC / normal PC)
3. Multi-language UI zaroori hai ya English-only theek hai?
4. License expiry ke baad restricted mode mein exactly kya band ho? (sirf naye enrollments, ya poora write access?)
5. Data retention period (kitne saal ka attendance rakhein)?

---

