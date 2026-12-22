export interface EmployeeDto{id:string;empCode:string;fullName:string;departmentId:string|null;departmentName:string|null;shiftId:string|null;shiftName:string|null;accessLevelId:string|null;accessLevelName:string|null;punchPolicyId:string|null;punchPolicyName:string|null;status:string;joinedAt:string|null;hasPhoto:boolean;photoUrl:string|null;photoUpdatedAt:string|null;photoContentType:string|null}
export interface CredentialDto{id:string;employeeId:string;deviceId:string;credentialType:string;templateRef:string|null;status:string;enrolledAt:string}
export interface AccessLevelDto{id:string;name:string;doorIds:string[]}
export interface DeviceOption{id:string;name:string}
export interface Page<T>{items:T[];total:number;page:number;pageSize:number}
