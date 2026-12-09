# 🖥️ Dashboard Wireframes — Complete Admin Panel

Text-based layouts for React/Next.js developer. Focus: **clarity, low training time, one-screen-one-task**. Desktop-first (1920×1080), responsive down to tablet.

---

## Global Shell (Every Page)

```
┌─────────────────────────────────────────────────────────────────────────────┐
│ ☰  ATTENDANCE SYSTEM        🔍 Search      ⚠️ License: 12 days    🔔 3  👤  │ ← Top bar (h=56)
├──────────────┬──────────────────────────────────────────────────────────────┤
│              │                                                              │
│  SIDEBAR     │  PAGE HEADER                                                 │
│  (w=240)     │  Title + Breadcrumb + Primary Action Button                  │
│              │  ─────────────────────────────────────────────────────       │
│  📊 Dashboard│                                                              │
│  🖥️ Devices  │                                                              │
│  🚪 Doors    │  MAIN CONTENT AREA                                           │
│  👥 Employees│                                                              │
│  ⏰ Attendance│                                                             │
│  📈 Reports  │                                                              │
│  🔑 License  │                                                              │
│  🛡️ Audit    │                                                              │
│  ⚙️ Settings │                                                              │
│              │                                                              │
│  ────────────│                                                              │
│  User: Admin │                                                              │
│  Logout ↩    │                                                              │
└──────────────┴──────────────────────────────────────────────────────────────┘
```

**Behavior:**
- Sidebar collapses on <1024px width (hamburger).
- License badge: 🟢 >15 days · 🟡 8–15 days · 🔴 expired · ⚫ no license.
- 🔔 bell = active alarms (forced doors, offline devices, denied access).
- 👤 dropdown = profile, change password, logout.

---

## 1. Login Page

```
┌───────────────────────────────────────────────────────────────┐
│                                                               │
│                    🏢 ATTENDANCE SYSTEM                       │
│                    Attendance & Access Control                │
│                                                               │
│                    ┌─────────────────────────┐                │
│                    │  Username               │                │
│                    │  ┌───────────────────┐  │                │
│                    │  │                   │  │                │
│                    │  └───────────────────┘  │                │
│                    │  Password               │                │
│                    │  ┌───────────────────┐  │                │
│                    │  │               👁  │  │                │
│                    │  └───────────────────┘  │                │
│                    │                         │                │
│                    │  [    LOG IN    ]       │                │
│                    │                         │                │
│                    │  ⚠️ Invalid credentials │                │
│                    └─────────────────────────┘                │
│                                                               │
│              v1.0.0 · License: Active (12 days)               │
└───────────────────────────────────────────────────────────────┘
```

**Behavior:** 5 failed attempts → 15-min lockout. JWT stored in `httpOnly` cookie.

---

## 2. Dashboard (Home)

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 📊 Dashboard                                            🔄 Refresh  ⚙️      │
├────────────────────────────────────────────────────────────────────────────┤
│ ⚠️ LICENSE EXPIRING — 12 days left. [Renew Now →]                          │  ← conditional
├────────────────────────────────────────────────────────────────────────────┤
│                                                                            │
│  ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐        │
│  │ 🖥️ 3/3   │ │ 🚪 3/3   │ │ 👥 47/50 │ │ ✓ 42    │ │ ✗ 5      │        │
│  │ Devices  │ │ Doors    │ │ Employees│ │ Present  │ │ Absent   │        │
│  │ online   │ │ online   │ │ active   │ │ today   │ │ today    │        │
│  └──────────┘ └──────────┘ └──────────┘ └──────────┘ └──────────┘        │
│                                                                            │
│  ┌──────────────────────────────────┐  ┌────────────────────────────────┐ │
│  │ LIVE PUNCHES                     │  │ DOOR STATUS                    │ │
│  │ ─────────────────────────────────│  │ ───────────────────────────────│ │
│  │ 🟢 14:32  Ali Raza    Door 1     │  │ 🟢 Door 1 (Main)     Locked    │ │
│  │ 🟢 14:28  Sara K.     Door 2     │  │ 🟢 Door 2 (Server)   Locked    │ │
│  │ 🔴 14:25  Usman       Door 3 ✗   │  │ 🟡 Door 3 (Store)    HOLD OPEN │ │
│  │ 🟢 14:15  Ayesha      Door 1     │  │                                │ │
│  │ 🟢 14:02  Bilal       Door 2     │  │ [🔓 Unlock All]  [🚨 Alarm]    │ │
│  │ ...                              │  │                                │ │
│  │ [View all →]                     │  │                                │ │
│  └──────────────────────────────────┘  └────────────────────────────────┘ │
│                                                                            │
│  ┌──────────────────────────────────┐  ┌────────────────────────────────┐ │
│  │ DEVICE HEALTH                    │  │ ACTIVE ALARMS                  │ │
│  │ ─────────────────────────────────│  │ ───────────────────────────────│ │
│  │ ZKTeco F18 · Door 1 · Online     │  │ 🚨 Door 3 held open > 60s      │ │
│  │ Hikvision DS-K1T · Door 2 · On   │  │    [Acknowledge]               │ │
│  │ ZKTeco inBio · Door 3 · Online   │  │ ⚠️ 3 denied attempts Door 2    │ │
│  │                                  │  │    [View]                      │ │
│  └──────────────────────────────────┘  └────────────────────────────────┘ │
│                                                                            │
│  ┌──────────────────────────────────┐  ┌────────────────────────────────┐ │
│  │ ATTENDANCE CHART (This Week)     │  │ TODAY'S SNAPSHOT               │ │
│  │ ─────────────────────────────────│  │ ───────────────────────────────│ │
│  │  ▁▂▅▇▆▄▃▅▆▇█▅                   │  │ Present:  42 (89%)             │ │
│  │  Mon Tue Wed Thu Fri Sat         │  │ Late:      3                   │ │
│  │                                  │  │ On Leave:  2                   │ │
│  │                                  │  │ Incomplete:1                   │ │
│  └──────────────────────────────────┘  └────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────────────────┘
```

**Real-time:** LIVE PUNCHES, DOOR STATUS, ACTIVE ALARMS use WebSocket. Others poll every 60s.

---

## 3. Devices Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🖥️ Devices                                              [+ Add Device]      │
├────────────────────────────────────────────────────────────────────────────┤
│ Filter: [All brands ▾] [Status: All ▾]  🔍 Search  [🔄 Sync All]          │
├────────────────────────────────────────────────────────────────────────────┤
│                                                                            │
│  ┌────────────────────────────────────────────────────────────────────┐   │
│  │ 🟢  Door 1 — Main Entrance                   [Edit] [⋯]            │   │
│  │     ZKTeco inBio-160 · 192.168.1.101:4370 · TCP                    │   │
│  │     SN: ZK-2024-001 · FW: 6.60.1 · Users: 47 · Logs: 12,340        │   │
│  │     Last sync: 2 min ago                                            │   │
│  │     [Test]  [Pull Logs]  [Push Users]  [Sync Access]  [🔓 Unlock] │   │
│  ├────────────────────────────────────────────────────────────────────┤   │
│  │ 🟢  Door 2 — Server Room                    [Edit] [⋯]             │   │
│  │     Hikvision DS-K1T341 · 192.168.1.102:80 · ISAPI                 │   │
│  │     SN: HK-2024-042 · FW: 2.2.3 · Users: 12 · Events: 4,100       │   │
│  │     Last sync: 30 sec ago                                           │   │
│  │     [Test]  [Pull Logs]  [Push Users]  [Sync Access]  [🔓 Unlock] │   │
│  ├────────────────────────────────────────────────────────────────────┤   │
│  │ 🔴  Door 3 — Store                          [Edit] [⋯]             │   │
│  │     ZKTeco K40 · 192.168.1.103:4370 · TCP                          │   │
│  │     ⚠️ OFFLINE — last seen 2h ago · Retry in 15s                   │   │
│  │     [Test]  [Reconnect]                                            │   │
│  └────────────────────────────────────────────────────────────────────┘   │
└────────────────────────────────────────────────────────────────────────────┘
```

### Add Device Modal

```
┌───────────────────────────────────────────────────────┐
│ Add Device                                        [×] │
├───────────────────────────────────────────────────────┤
│ Name *         [_____________________________]       │
│ Brand *        [ZKTeco ▾]                            │
│ Model          [_____________________________]       │
│ Protocol *     [TCP ▾]  (TCP / UDP / ISAPI / MQTT)   │
│ IP Address *   [192.168.1.      ]                    │
│ Port *         [4370         ]                       │
│ Door           [Door 1 ▾]  (optional)                │
│ Username       [___________] (ISAPI/MQTT only)       │
│ Password       [___________]                         │
│                                                       │
│ [Test Connection]  → ✓ Reachable                     │
│                                                       │
│                    [Cancel]  [Save & Connect]        │
└───────────────────────────────────────────────────────┘
```

**Behavior:** "Save & Connect" pehle connection test karta hai. Fail → save as offline + alert.

---

## 4. Doors & Access Control

### 4a. Doors Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🚪 Doors                                                [+ Add Door]       │
├────────────────────────────────────────────────────────────────────────────┤
│ ┌──────────────────────────────────────────────────────────────────────┐  │
│ │ 🟢 Door 1 — Main Entrance                         [Edit] [⋯]         │  │
│ │ Lock: Fail-Secure  ·  Devices: ZKTeco inBio-160 (in+out)             │  │
│ │ Access Levels: Admin, Manager, Staff                                 │  │
│ │ Status: Locked  ·  Last event: Ali Raza granted 14:32                │  │
│ │ [🔓 Unlock] [📋 Events] [🚨 Lockdown]                                │  │
│ ├──────────────────────────────────────────────────────────────────────┤  │
│ │ 🟢 Door 2 — Server Room                           [Edit] [⋯]         │  │
│ │ Lock: Fail-Secure  ·  Devices: Hikvision DS-K1T341                   │  │
│ │ Access Levels: Admin only  ·  Interlock: Door 1                      │  │
│ │ Status: Locked                                                       │  │
│ │ [🔓 Unlock] [📋 Events] [🚨 Lockdown]                                │  │
│ ├──────────────────────────────────────────────────────────────────────┤  │
│ │ 🟡 Door 3 — Store                                 [Edit] [⋯]         │  │
│ │ Lock: Fail-Safe  ·  Devices: ZKTeco K40                              │  │
│ │ Access Levels: Admin, Store Staff                                    │  │
│ │ ⚠️ HELD OPEN 2m 34s  ·  [Acknowledge]                                │  │
│ │ [🔒 Lock] [📋 Events] [🚨 Lockdown]                                  │  │
│ └──────────────────────────────────────────────────────────────────────┘  │
└────────────────────────────────────────────────────────────────────────────┘
```

### 4b. Access Levels Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🎫 Access Levels                                        [+ New Level]      │
├────────────────────────────────────────────────────────────────────────────┤
│ ┌──────────────────────────────────────────────────────────────────────┐  │
│ │ ADMIN ACCESS                                          [Edit] [⋯]     │  │
│ │ Doors: Door 1 · Door 2 · Door 3                                      │  │
│ │ Time Zone: 24/7 · Employees: 3                                        │  │
│ │ [View Employees]  [Apply to All Devices]                             │  │
│ ├──────────────────────────────────────────────────────────────────────┤  │
│ │ OFFICE STAFF                                          [Edit] [⋯]     │  │
│ │ Doors: Door 1 · Door 2                                               │  │
│ │ Time Zone: Office Hours (Mon-Fri 9-18) · Employees: 32               │  │
│ ├──────────────────────────────────────────────────────────────────────┤  │
│ │ STORE STAFF                                           [Edit] [⋯]     │  │
│ │ Doors: Door 3                                                        │  │
│ │ Time Zone: Store Hours (10-17) · Employees: 8                        │  │
│ └──────────────────────────────────────────────────────────────────────┘  │
└────────────────────────────────────────────────────────────────────────────┘
```

### Access Level Editor Modal

```
┌─────────────────────────────────────────────────────────────┐
│ Edit Access Level: Office Staff                        [×]  │
├─────────────────────────────────────────────────────────────┤
│ Name *      [Office Staff______________________]            │
│                                                             │
│ Time Zone * [Office Hours (Mon-Fri 9-18) ▾]  [+ New TZ]    │
│                                                             │
│ Doors Access:                                               │
│   ☑ Door 1 — Main Entrance                                  │
│   ☑ Door 2 — Server Room                                    │
│   ☐ Door 3 — Store                                          │
│                                                             │
│ Employees in this level: 32                                 │
│ [View List]                                                 │
│                                                             │
│ ⓘ Changes will sync to devices automatically.               │
│                                                             │
│                            [Cancel]  [Save & Sync]          │
└─────────────────────────────────────────────────────────────┘
```

### 4c. Time Zones Page (Tab within Access Control)

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ⏰ Time Zones                                 [+ New Time Zone]             │
├────────────────────────────────────────────────────────────────────────────┤
│ ┌─────────────────────────────────────────────────────────────────────┐   │
│ │ 24/7                                               [Edit] [⋯]       │   │
│ │ All days, all hours · Holidays: None                                │   │
│ ├─────────────────────────────────────────────────────────────────────┤   │
│ │ Office Hours                                       [Edit] [⋯]       │   │
│ │ Mon-Fri: 09:00–18:00 · Sat: 09:00–14:00 · Sun: OFF                  │   │
│ │ Holidays: Pakistan Holidays 2026                                    │   │
│ ├─────────────────────────────────────────────────────────────────────┤   │
│ │ Night Shift                                        [Edit] [⋯]       │   │
│ │ Mon-Sat: 22:00–06:00 (crosses midnight) · Sun: OFF                  │   │
│ └─────────────────────────────────────────────────────────────────────┘   │
└────────────────────────────────────────────────────────────────────────────┘
```

---

## 5. Employees Page

### 5a. Employee List

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 👥 Employees                                          [+ Add Employee]      │
├────────────────────────────────────────────────────────────────────────────┤
│ [Dept: All ▾] [Status: Active ▾] [Access Level: All ▾] 🔍  [📤 Export]    │
├────────────────────────────────────────────────────────────────────────────┤
│  ┌────────────────────────────────────────────────────────────────────┐   │
│  │ ☐ Emp Code │ Name         │ Dept   │ Shift   │ Access   │ Status   │   │
│  ├────────────────────────────────────────────────────────────────────┤   │
│  │ ☐ EMP001   │ Ali Raza     │ IT     │ Day     │ Admin    │ 🟢 Active│   │
│  │ ☐ EMP002   │ Sara Khan    │ HR     │ Day     │ Manager  │ 🟢 Active│   │
│  │ ☐ EMP003   │ Bilal Ahmed  │ Store  │ Day     │ Store    │ 🟢 Active│   │
│  │ ☐ EMP004   │ Ayesha Malik │ Finance│ Day     │ Staff    │ 🟡 Leave │   │
│  │ ☐ EMP005   │ Usman Tariq  │ IT     │ Night   │ Admin    │ 🟢 Active│   │
│  └────────────────────────────────────────────────────────────────────┘   │
│                                                             [Bulk Actions] │
│   Showing 1–5 of 47  ·  Page 1 of 10    [<] [1] [2] ... [10] [>]          │
└────────────────────────────────────────────────────────────────────────────┘
```

### 5b. Employee Detail / Edit

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ← Employees / Ali Raza                                     [Save] [Delete]│
├────────────────────────────────────────────────────────────────────────────┤
│ ┌── BASIC INFO ─────────────────────┐  ┌── CREDENTIALS ──────────────────┐│
│ │ Emp Code:  EMP001                 │  │ Door 1 (Face ID):     ✓ Active ││
│ │ Full Name: [Ali Raza________]     │  │ Door 2 (Card 1234):   ✓ Active ││
│ │ Dept:      [IT ▾]                 │  │ Door 1 (Fingerprint): pending  ││
│ │ Shift:     [Day ▾]                │  │ [+ Add Credential]             ││
│ │ Joined:    [2024-01-15]           │  │                                ││
│ │ Status:    [Active ▾]             │  └────────────────────────────────┘│
│ └───────────────────────────────────┘                                      │
│                                                                            │
│ ┌── ACCESS CONTROL ─────────────────────────────────────────────────────┐ │
│ │ Access Level: [Admin ▾]                                              │ │
│ │  → Door 1 · Door 2 · Door 3 · Time Zone: 24/7                        │ │
│ │                                                                       │ │
│ │ Door Overrides (exceptions):                                         │ │
│ │  ┌─────────────────────────────────────────────────────────────┐    │ │
│ │  │ Door 3  │ ❌ Deny │ 2026-12-01 → 2026-12-15 │ Reason: Leave  │ 🗑  │ │
│ │  └─────────────────────────────────────────────────────────────┘    │ │
│ │  [+ Add Override]                                                    │ │
│ │                                                                       │ │
│ │ [Sync to All Devices]                                                 │ │
│ └───────────────────────────────────────────────────────────────────────┘ │
│                                                                            │
│ ┌── RECENT ATTENDANCE (Last 7 Days) ────────────────────────────────────┐ │
│ │ Mon 09:02 → 18:05 · 9h 03m · On time                                  │ │
│ │ Tue 09:15 → 18:00 · 8h 45m · Late 15m                                 │ │
│ │ Wed 08:58 → 20:30 · 11h 32m · OT 2h 30m                               │ │
│ │ Thu 09:00 → 13:00 · 14:00 → 18:00 · Break 1h                          │ │
│ │ Fri 09:00 → INCOMPLETE ⚠️                                             │ │
│ │ [View full attendance →]                                              │ │
│ └───────────────────────────────────────────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────────────────┘
```

### Add Credential Modal

```
┌──────────────────────────────────────────────────────────┐
│ Add Credential: Ali Raza (EMP001)                    [×] │
├──────────────────────────────────────────────────────────┤
│ Device *      [Door 1 — ZKTeco inBio-160 ▾]             │
│ Type *        [Face ▾]  (Face / Fingerprint / Card/PIN) │
│                                                          │
│ Enrollment Mode:                                         │
│   ⦿ Enroll on device (recommended)                      │
│   ○ Manual card entry                                   │
│                                                          │
│ Card Number   [__________] (only if type = Card)       │
│                                                          │
│ ⓘ Employee must go to the device and scan within        │
│   60 seconds after clicking "Start Enrollment".         │
│                                                          │
│                    [Cancel]  [Start Enrollment]         │
└──────────────────────────────────────────────────────────┘
```

---

## 6. Attendance Page

### 6a. Attendance List (Daily View)

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ⏰ Attendance                                                              │
├────────────────────────────────────────────────────────────────────────────┤
│ [Daily] [Monthly] [Range]    Date: [2026-12-03 📅]    [🔄 Recompute]       │
│ [Dept: All ▾] [Status: All ▾] 🔍 Search                       [📤 Excel]  │
├────────────────────────────────────────────────────────────────────────────┤
│ Summary: 47 employees · 42 present · 3 late · 2 leave · 1 incomplete      │
│                                                              (Last recompute│
│                                                               14:30:05)    │
├────────────────────────────────────────────────────────────────────────────┤
│  ┌──────────────────────────────────────────────────────────────────────┐ │
│  │ Emp    │ Name       │ In     │ Out    │ Work  │ Late │ Status        │ │
│  ├──────────────────────────────────────────────────────────────────────┤ │
│  │ EMP001 │ Ali Raza   │ 09:02  │ 18:05  │ 9h03m │ —    │ 🟢 Present    │ │
│  │ EMP002 │ Sara Khan  │ 09:15  │ 18:00  │ 8h45m │ 15m  │ 🟡 Late       │ │
│  │ EMP003 │ Bilal      │ 08:58  │ 20:30  │ 11h32 │ —    │ 🟢 Present+OT │ │
│  │ EMP004 │ Ayesha     │ —      │ —      │ 0     │ —    │ ⚫ On Leave    │ │
│  │ EMP005 │ Usman      │ 09:00  │ —      │ 0     │ —    │ ⚠️ Incomplete │ │
│  └──────────────────────────────────────────────────────────────────────┘ │
│                                     [< Prev Day]  [Today]  [Next Day >]   │
└────────────────────────────────────────────────────────────────────────────┘
```

### 6b. Employee Day Drill-Down (Punch Pairs)

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ← Attendance / Ali Raza (EMP001) / 2026-12-03               [Recompute]    │
├────────────────────────────────────────────────────────────────────────────┤
│ ┌── SUMMARY ────────────────────────────────────────────────────────────┐ │
│ │ Shift: Day (09:00-18:00, grace 15m)  ·  Policy: Infinite              │ │
│ │ First IN:  09:02  ·  Last OUT: 18:05                                  │ │
│ │ Total Work: 9h 03m  ·  Break: 1h 00m  ·  OT: 0h 00m                   │ │
│ │ Status: 🟢 Present                                                    │ │
│ └────────────────────────────────────────────────────────────────────────┘ │
│                                                                            │
│ ┌── PUNCH PAIRS ────────────────────────────────────────────────────────┐ │
│ │ #  │ IN     │ OUT    │ Duration │ Break? │ Type                       │ │
│ │ ───┼────────┼────────┼──────────┼────────┼────────────────────────────│ │
│ │ 1  │ 09:02  │ 13:00  │ 3h 58m   │ No     │ Face                       │ │
│ │ 2  │ 13:00  │ 14:00  │ 1h 00m   │ Yes    │ Face                       │ │
│ │ 3  │ 14:00  │ 18:05  │ 4h 05m   │ No     │ Face                       │ │
│ │ ──────────────────────────────────────────────────────────────────────│ │
│ │ Total Work: 8h 03m  +  Break: 1h 00m                                  │ │
│ └────────────────────────────────────────────────────────────────────────┘ │
│                                                                            │
│ ┌── RAW PUNCHES (audit) ────────────────────────────────────────────────┐ │
│ │ 09:02:14  Door 1  Face       ✓ accepted                               │ │
│ │ 13:00:03  Door 1  Face       ✓ accepted                               │ │
│ │ 14:00:11  Door 1  Face       ✓ accepted                               │ │
│ │ 18:05:22  Door 1  Face       ✓ accepted                               │ │
│ │ 18:05:25  Door 1  Card       ⊘ duplicate (3s from prev)               │ │
│ └────────────────────────────────────────────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────────────────┘
```

**Key:** Kaunse punches duplicate the, kaunse pairs bane, break kaise deduct hua — sab transparent. Admin ko doubt na rahe.

### 6c. Monthly Calendar View

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ⏰ Attendance / Monthly       Employee: [All ▾]  Month: [Dec 2026 ▾]      │
├────────────────────────────────────────────────────────────────────────────┤
│  Ali Raza (EMP001)                                                        │
│  ┌────┬────┬────┬────┬────┬────┬────┐                                     │
│  │Mon │Tue │Wed │Thu │Fri │Sat │Sun │                                     │
│  ├────┼────┼────┼────┼────┼────┼────┤                                     │
│  │ 1  │ 2  │ 3  │ 4  │ 5  │ 6  │ 7  │                                     │
│  │ 🟢 │ 🟢 │ 🟡 │ 🟢 │ 🟢 │ 🟢 │ ⚫ │                                     │
│  │9h  │9h  │8h  │9h  │8.5 │5h  │Off │                                     │
│  ├────┼────┼────┼────┼────┼────┼────┤                                     │
│  │ 8  │ 9  │ 10 │ 11 │ 12 │ 13 │ 14 │                                     │
│  │ 🟢 │ ⚠️ │ 🟢 │ 🟢 │ 🟢 │ 🟢 │ ⚫ │                                     │
│  │9h  │INC │9h  │9h  │9h  │4h  │Off │                                     │
│  └────┴────┴────┴────┴────┴────┴────┘                                     │
│                                                                            │
│  Legend:  🟢 Present  🟡 Late  ⚠️ Incomplete  ⚫ Off  🟣 Leave  🔴 Absent │
│                                                                            │
│  Month totals: 22 working days · 20 present · 1 late · 1 incomplete       │
│  Total hours: 176h 30m · Avg: 8h 01m/day                                 │
└────────────────────────────────────────────────────────────────────────────┘
```

---

## 7. Reports Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 📈 Reports                                                                 │
├────────────────────────────────────────────────────────────────────────────┤
│  ┌────────────────────┐  ┌────────────────────┐  ┌────────────────────┐  │
│  │ 📊 DAILY ATTENDANCE│  │ 📅 MONTHLY SUMMARY │  │ ⏰ LATE / EARLY-OUT│  │
│  │ Per-employee day   │  │ Per-employee month │  │ Late arrivals      │  │
│  │ record             │  │ totals             │  │                    │  │
│  └────────────────────┘  └────────────────────┘  └────────────────────┘  │
│  ┌────────────────────┐  ┌────────────────────┐  ┌────────────────────┐  │
│  │ 🕐 OVERTIME        │  │ ❌ ABSENT LIST     │  │ 🚪 ACCESS LOG      │  │
│  │ OT by employee     │  │ Absent employees   │  │ Door-wise events   │  │
│  └────────────────────┘  └────────────────────┘  └────────────────────┘  │
│  ┌────────────────────┐  ┌────────────────────┐  ┌────────────────────┐  │
│  │ 🚫 DENIED ACCESS   │  │ 🚶 MOVEMENT TIMELINE│ │ 🛡️ AUDIT LOG      │  │
│  │ Denied attempts    │  │ Employee door path │  │ System changes     │  │
│  └────────────────────┘  └────────────────────┘  └────────────────────┘  │
└────────────────────────────────────────────────────────────────────────────┘
```

### Sample Report Viewer (e.g. Monthly Summary)

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 📅 Monthly Attendance Report                                               │
├────────────────────────────────────────────────────────────────────────────┤
│ From: [2026-11-01]  To: [2026-11-30]  Dept: [All ▾]                       │
│ Format: [Excel ▾]  [Generate]                                             │
├────────────────────────────────────────────────────────────────────────────┤
│ Preview:                                                                   │
│  ┌─────────────────────────────────────────────────────────────────────┐  │
│  │ Emp    │ Name      │ Work Days │ Present │ Late │ Absent │ Hours    │  │
│  ├─────────────────────────────────────────────────────────────────────┤  │
│  │ EMP001 │ Ali Raza  │ 22        │ 22      │ 0    │ 0      │ 176h 30m │  │
│  │ EMP002 │ Sara Khan │ 22        │ 20      │ 3    │ 2      │ 152h 15m │  │
│  │ ...                                                                  │  │
│  └─────────────────────────────────────────────────────────────────────┘  │
│                                                                            │
│  [📥 Download Excel]  [📥 Download PDF]  [📧 Email to HR]                 │
└────────────────────────────────────────────────────────────────────────────┘
```

---

## 8. License Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🔑 License                                                                 │
├────────────────────────────────────────────────────────────────────────────┤
│ ┌── CURRENT LICENSE ────────────────────────────────────────────────────┐ │
│ │                                                                        │ │
│ │  STATUS:  🟡 EXPIRING SOON  —  12 days remaining                       │ │
│ │                                                                        │ │
│ │  Customer:  Acme Pvt Ltd                                              │ │
│ │  Email:     admin@acme.pk                                              │ │
│ │  Tier:      Professional                                               │ │
│ │  Issued:    2026-01-01                                                 │ │
│ │  Expires:   2026-07-01  (in 12 days)                                   │ │
│ │  Grace:     7 days after expiry                                        │ │
│ │                                                                        │ │
│ │  Features:                                                             │ │
│ │   ✓ Max Devices: 10      ✓ Max Doors: 5      ✓ Max Employees: 500    │ │
│ │   ✓ Access Control       ✓ Advanced Reports                            │ │
│ │                                                                        │ │
│ │  HWID: a3f2c8d41b9e7f6e2c5a3f8d9e1b4c7a...     [📋 Copy]            │ │
│ │                                                                        │ │
│ │  ┌──────────────────────┐  ┌────────────────────────────┐             │ │
│ │  │ 📥 Import New License│  │ 📋 Generate Renewal Request│             │ │
│ │  └──────────────────────┘  └────────────────────────────┘             │ │
│ └────────────────────────────────────────────────────────────────────────┘ │
│                                                                            │
│ ┌── LICENSE HISTORY ────────────────────────────────────────────────────┐ │
│ │ Date         │ Type      │ Expiry     │ Status                        │ │
│ │ 2026-01-01   │ New       │ 2026-07-01 │ Active                        │ │
│ │ 2025-07-01   │ Renewal   │ 2026-01-01 │ Expired                       │ │
│ │ 2025-01-01   │ Initial   │ 2025-07-01 │ Expired                       │ │
│ └────────────────────────────────────────────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────────────────┘
```

### Import License Modal

```
┌─────────────────────────────────────────────────────────────┐
│ Import New License                                      [×] │
├─────────────────────────────────────────────────────────────┤
│                                                             │
│  Drag & drop .lic file here, or click to browse            │
│  ┌───────────────────────────────────────────────────────┐ │
│  │                                                       │ │
│  │              📁 Drop license.lic here                 │ │
│  │                                                       │ │
│  └───────────────────────────────────────────────────────┘ │
│                                                             │
│  ⓘ This will replace your current license.                │
│  ⓘ HWID must match this machine:                           │
│     a3f2c8d41b9e7f6e...                                    │
│                                                             │
│                              [Cancel]  [Validate & Import] │
└─────────────────────────────────────────────────────────────┘
```

### Renewal Request Modal

```
┌─────────────────────────────────────────────────────────────┐
│ Generate Renewal Request                                [×] │
├─────────────────────────────────────────────────────────────┤
│                                                             │
│  This request will contain:                                 │
│   • Your HWID (a3f2c8d41b9e7f...)                          │
│   • Customer name                                           │
│   • Requested at: 2026-06-19 14:30                          │
│                                                             │
│  Customer Name *  [Acme Pvt Ltd__________________]         │
│  Notes            [Annual renewal_______________]           │
│                                                             │
│  [📥 Download Request File (renewal-req.json)]             │
│                                                             │
│  ⓘ Send this file to your vendor. You will receive a       │
│    new .lic file to import.                                │
│                                                             │
│                                            [Close]          │
└─────────────────────────────────────────────────────────────┘
```

### Restricted Mode Banner (When Expired)

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🔴 LICENSE EXPIRED — Restricted mode active                                │
│                                                                             │
│ The system is running in read-only mode. Data capture continues but        │
│ configuration changes are blocked.                                          │
│                                                                             │
│ To restore full functionality, import a valid license.                     │
│                                                    [📥 Import License]      │
└────────────────────────────────────────────────────────────────────────────┘
```

---

## 9. Audit Log Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🛡️ Audit Log                                                               │
├────────────────────────────────────────────────────────────────────────────┤
│ User: [All ▾]  Action: [All ▾]  From: [____]  To: [____]  🔍             │
├────────────────────────────────────────────────────────────────────────────┤
│  ┌──────────────────────────────────────────────────────────────────────┐ │
│  │ Time       │ User   │ Action            │ Entity       │ IP           │ │
│  ├──────────────────────────────────────────────────────────────────────┤ │
│  │ 14:35:22   │ admin  │ device.add        │ ZKTeco K40   │ 192.168.1.10│ │
│  │ 14:20:15   │ admin  │ employee.update   │ EMP003       │ 192.168.1.10│ │
│  │ 14:05:00   │ hr     │ report.export     │ Monthly Nov  │ 192.168.1.50│ │
│  │ 13:45:10   │ admin  │ license.import    │ acme.lic     │ 192.168.1.10│ │
│  │ 13:20:00   │ guard  │ door.unlock       │ Door 3       │ 192.168.1.60│ │
│  └──────────────────────────────────────────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────────────────┘
```

---

## 10. Settings Page

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ⚙️ Settings                                                                │
├────────────────────────────────────────────────────────────────────────────┤
│ Tabs:  [General] [Punch Policy] [Shifts] [Departments] [Users] [Backup]   │
├────────────────────────────────────────────────────────────────────────────┤
│                                                                            │
│ ┌── GENERAL ────────────────────────────────────────────────────────────┐ │
│ │ Company Name     [Acme Pvt Ltd_________________________]              │ │
│ │ Timezone         [Asia/Karachi (UTC+5) ▾]                             │ │
│ │ Language         [English ▾]  (English / Urdu)                        │ │
│ │ Date Format      [YYYY-MM-DD ▾]                                       │ │
│ │                                                                       │ │
│ │ Real-time updates:   ☑ Enabled  (WebSocket push)                     │ │
│ │ Auto-sync interval:  [30] seconds                                     │ │
│ │ Duplicate punch window (default): [60] seconds                       │ │
│ └───────────────────────────────────────────────────────────────────────┘ │
│                                                                            │
│ ┌── BACKUP ─────────────────────────────────────────────────────────────┐ │
│ │ Last backup: 2026-12-02 23:00 · 245 MB                                │ │
│ │ Auto-backup: ☑ Daily at [23:00]                                       │ │
│ │ Retention:   [30] days                                                │ │
│ │                                                                       │ │
│ │ [⬇ Download Backup Now]   [⬆ Restore from Backup]                    │ │
│ └───────────────────────────────────────────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────────────────┘
```

### Punch Policy Tab

```
┌────────────────────────────────────────────────────────────────────────────┐
│ 🧮 Punch Policies                                      [+ New Policy]      │
├────────────────────────────────────────────────────────────────────────────┤
│ ┌──────────────────────────────────────────────────────────────────────┐  │
│ │ DEFAULT POLICY ⭐                                    [Edit] [⋯]     │  │
│ │ Type: Infinite (all punches)                                        │  │
│ │ Duplicate window: 60s                                               │  │
│ │ Max punches/day: unlimited                                          │  │
│ │ Incomplete handling: Mark as incomplete                             │  │
│ │ Break deduction: 0 min                                              │  │
│ ├──────────────────────────────────────────────────────────────────────┤  │
│ │ TWO-PUNCH POLICY                                     [Edit] [⋯]     │  │
│ │ Type: Two-punch (first IN, last OUT)                                │  │
│ │ Duplicate window: 60s                                               │  │
│ │ Incomplete handling: Use shift end time                             │  │
│ └──────────────────────────────────────────────────────────────────────┘  │
└────────────────────────────────────────────────────────────────────────────┘
```

---

## 11. Real-Time Notifications (Toast + Bell)

### Toast (Bottom-Right, Auto-dismiss)

```
                    ┌──────────────────────────────────┐
                    │ 🟢 Access Granted                │
                    │ Ali Raza → Door 1 (Face)         │
                    │ 14:32:15                         │
                    └──────────────────────────────────┘
```

### Bell Dropdown

```
┌─────────────────────────────────────────┐
│ Notifications                       [×] │
├─────────────────────────────────────────┤
│ 🚨 Door 3 held open > 60s               │
│    2 min ago              [Acknowledge] │
├─────────────────────────────────────────┤
│ ⚠️ Device offline: ZKTeco K40 (Door 3)  │
│    2h ago                 [Reconnect]   │
├─────────────────────────────────────────┤
│ 🔑 License expires in 12 days           │
│    [Renew →]                            │
├─────────────────────────────────────────┤
│ [Mark all as read]                      │
└─────────────────────────────────────────┘
```

---

## 12. Role-Based Visibility

| Section | Admin | HR | Guard |
|---------|:-----:|:--:|:-----:|
| Dashboard | ✅ | ✅ | ✅ (limited) |
| Devices | ✅ full | ❌ | ❌ |
| Doors | ✅ full | 👁 view | ✅ unlock |
| Access Levels | ✅ | ❌ | ❌ |
| Time Zones | ✅ | ❌ | ❌ |
| Employees | ✅ | ✅ | ❌ |
| Attendance | ✅ | ✅ | 👁 view |
| Reports | ✅ | ✅ | ❌ |
| License | ✅ | ❌ | ❌ |
| Audit | ✅ | 👁 view | ❌ |
| Settings | ✅ | ❌ | ❌ |
| Emergency Unlock All | ✅ | ❌ | ❌ |
| Recompute Attendance | ✅ | ✅ | ❌ |

---

## 13. Component Library (Reusable)

React dev ko yeh base components banane hain:

| Component | Used In |
|-----------|---------|
| `<StatusBadge>` | All — 🟢 online, 🟡 warning, 🔴 error, ⚫ offline |
| `<DataTable>` | Devices, Doors, Employees, Attendance, Reports (with sort/filter/pagination) |
| `<StatCard>` | Dashboard (big number + label + trend) |
| `<PageHeader>` | All pages — title + actions |
| `<Modal>` | Add/Edit dialogs |
| `<Toast>` | Real-time events |
| `<ConfirmDialog>` | Destructive actions (delete, unlock all) |
| `<EmptyState>` | No devices, no employees, no data |
| `<LoadingSkeleton>` | During fetch |
| `<LicenseBanner>` | Top of every page — conditional |
| `<DeviceCard>` | Devices page |
| `<DoorCard>` | Doors page |
| `<PunchPairTable>` | Attendance drill-down |
| `<DateRangePicker>` | Reports |
| `<UploadZone>` | License import |

---

## 14. Design System Quick Reference

| Token | Value | Notes |
|-------|-------|-------|
| **Primary** | `#2563eb` | Buttons, links |
| **Success** | `#16a34a` | Present, granted, online |
| **Warning** | `#eab308` | Late, expiring, held |
| **Danger** | `#dc2626` | Absent, denied, alarm |
| **Neutral** | `#64748b` | Text, borders |
| **Background** | `#f8fafc` | Page bg |
| **Surface** | `#ffffff` | Cards |
| **Radius** | `8px` | Cards, buttons |
| **Spacing** | `4, 8, 12, 16, 24, 32` | 4px grid |
| **Font** | Inter / system-ui | 14px base |
| **Font weights** | 400, 500, 600, 700 | |
| **Shadow** | `0 1px 3px rgba(0,0,0,.1)` | Cards |
| **Transition** | `150ms ease-out` | Hover |

---

## 15. Responsive Behavior

| Breakpoint | Layout |
|------------|--------|
| **≥1280px** (desktop) | Full sidebar + 2-col grids |
| **1024–1279px** (laptop) | Sidebar collapses to icons + 2-col kept |
| **768–1023px** (tablet) | Sidebar drawer + 1-col + tables scroll horizontally |
| **<768px** (mobile) | Bottom nav + stacked cards (not full featured, view-only for attendance) |

---

## 🎯 Implementation Order (Friendly Roadmap)

**Phase 1 — Skeleton (2 days):**
Login → Shell → Dashboard stats cards → Empty pages

**Phase 2 — Devices (3 days):**
Device list → Add modal → Test connection → Status

**Phase 3 — Employees (3 days):**
List → Add/Edit → Access level assign

**Phase 4 — Attendance (4 days):**
Daily list → Employee drill-down → Recompute

**Phase 5 — Access Control (3 days):**
Doors → Access Levels → Time Zones

**Phase 6 — Reports (3 days):**
Report list → Viewer → Export

**Phase 7 — License (2 days):**
Status → Import → Renewal request → Banner

**Phase 8 — Polish (3 days):**
Real-time toasts → Bell → Audit → Settings → Role-based hide

Total: ~23 working days for a solo frontend dev (with backend ready).

---

