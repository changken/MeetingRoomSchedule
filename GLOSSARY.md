# Meeting Room Booking

讓組織內部的員工預約單一據點的會議室，並且在沒人使用時把會議室釋放出來。

## Language

### Rooms & time

**Room（會議室）**:
可以被預約的實體空間，有自己的容量和設備。
_Avoid_: Space、場地、空間

**Capacity（容量）**:
一間 Room 最多能容納的人數。

**Equipment（設備）**:
Room 裡固定配備、可以當作找房條件的設施，例如投影機、視訊設備、白板。
_Avoid_: Facility、Amenity

**Deactivated Room（停用的會議室）**:
不再接受新 Booking 的 Room。
_Avoid_: Deleted、Archived

**Period（時段）**:
一筆 Booking 佔用的時間範圍。包含開始、不包含結束，所以 10:00–11:00 和 11:00–12:00 不算重疊。
_Avoid_: Time slot

**Slot（時間格）**:
Period 的開始和結束都必須對齊的固定長度時間單位。
_Avoid_: Block

**Opening Hours（開放時間）**:
一週當中 Room 開放預約的固定時間範圍。
_Avoid_: Business hours、營業時間

**Booking Horizon（預約期限）**:
從現在起，Booking 的開始時間最遠可以排到多久以後。

**Available（可用）**:
Room 在某段 Period 內沒有被停用，也沒有任何 Active Booking 佔住。
_Avoid_: Free、Vacant

**Room Search（找空房）**:
依 Period、人數和 Equipment，找出所有 Available 的 Room。

**Room Schedule（會議室時程）**:
某間 Room 在一段日期內的所有 Active Booking，所有 Employee 都看得到。
_Avoid_: Calendar

### People

**Employee（員工）**:
組織事先登錄、可以預約 Room 的成員。能登入不代表就是 Employee。
_Avoid_: Member、User

**Account（帳號）**:
Auth 供應商那邊的登入身分；只有對應到 Employee 的 Account 才能使用系統。
_Avoid_: User

**Organizer（預約人）**:
建立並擁有某一筆 Booking 的 Employee。
_Avoid_: Booker、Host、Owner

**Admin（管理員）**:
擁有管理權限的 Employee，負責維護 Room 和 Equipment。

### Bookings

**Booking（預約）**:
某位 Employee 在某間 Room 佔用一段 Period 的紀錄。
_Avoid_: Reservation；也不要叫「會議／Meeting」，因為未報到而被釋放的 Booking 根本沒開會

**Subject（主題）**:
Booking 必填的簡短說明，所有 Employee 都看得到。
_Avoid_: Title、會議名稱

**Expected Attendees（預計人數）**:
Organizer 預估這筆 Booking 會有多少人使用。
_Avoid_: Headcount、Participants、與會者

**Active Booking（有效預約）**:
狀態是 Confirmed 或 Checked-in、仍然佔住 Period 的 Booking。

**Confirmed（已預約）**:
Booking 已經成立、佔住 Period，但還沒報到。

**Checked-in（已報到）**:
Organizer 已經在 Check-in Window 內報到的 Booking。

**Cancelled（已取消）**:
報到之前由 Organizer 或 Admin 主動撤銷、不再佔住 Period 的 Booking。

**Released（已釋放）**:
因為 No-show Release 而不再佔住 Period 的 Booking。

**Cancel（取消）**:
Organizer 或 Admin 在報到之前主動撤銷一筆 Booking、讓出 Period 的動作。
_Avoid_: Delete、Release

**Reschedule（改期）**:
把一筆還沒開始的 Booking 移到另一個 Period 或 Room（也可以同時調整 Expected Attendees），Booking 本身還是同一筆。
_Avoid_: 先取消再重新預約

### Check-in

**Check-in（報到）**:
Organizer 在 Check-in Window 內確認這筆 Booking 確實有人在使用的動作。

**Check-in Window（報到時窗）**:
一筆 Booking 可以報到的時間範圍，從開始前一小段時間到開始後的寬限時間結束為止。
_Avoid_: Grace period（那只是時窗的後半段）

**No-show Release（未報到釋放）**:
Booking 過了 Check-in Window 還沒有報到，系統把它釋放、讓出 Period。
_Avoid_: 自動取消（取消是人主動做的事）
