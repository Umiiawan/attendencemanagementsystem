export interface AttendanceDailyDto{summaryId:string;employeeId:string;employeeCode:string;employeeName:string;departmentId:string|null;department:string|null;date:string;firstIn:string|null;lastOut:string|null;workMinutes:number;breakMinutes:number;lateMinutes:number;earlyOutMinutes:number;overtimeMinutes:number;status:string;employeePhotoUrl:string|null;employeeHasPhoto:boolean;employeePhotoContentType:string|null}
export interface AttendanceLogDto{id:string;employeeId:string|null;employeeCode:string|null;employeeName:string|null;deviceId:string|null;doorId:string|null;punchTime:string;verificationType:string;direction:string;isProcessed:boolean;snapshotUrl?:string|null}
export interface PunchPairDto{index:number;inTime:string;outTime:string|null;durationMinutes:number|null;isBreak:boolean}
export interface AttendanceDetail{summary:AttendanceDailyDto;pairs:PunchPairDto[]}
export interface Page<T>{items:T[];total:number;page:number;pageSize:number}
