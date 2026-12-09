export interface DeviceDto{id:string;name:string;brand:string;model:string|null;ipAddress:string;port:number;protocol:string;status:string;lastSeenAt:string|null}
export interface DeviceInput{name:string;brand:string;model:string|null;ipAddress:string;port:number;protocol:string}
export interface Page<T>{items:T[];total:number;page:number;pageSize:number}
