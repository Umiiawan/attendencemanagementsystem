import { useMutation,useQuery,useQueryClient } from '@tanstack/react-query';import { api } from '../../../lib/api';
export interface Door {id:string;name:string;lockType:string;status:string;deviceIds:string[]}
export function useDoors(){return useQuery({queryKey:['doors'],queryFn:async()=> (await api.get<Door[]>('/doors')).data})}
export function useDoorAction(){const q=useQueryClient();return useMutation({mutationFn:async(x:{id:string;action:'unlock'|'lock'|'delete';name?:string;lockType?:string})=>x.action==='unlock'||x.action==='lock'?(await api.post(`/doors/${x.id}/${x.action}`)).data:x.action==='delete'?api.delete(`/doors/${x.id}`):(await api.put(`/doors/${x.id}`,{name:x.name,lockType:x.lockType})).data,onSuccess:()=>q.invalidateQueries({queryKey:['doors']})})}
export function useCreateDoor(){const q=useQueryClient();return useMutation({mutationFn:async(x:{name:string;lockType:string})=>(await api.post('/doors',x)).data,onSuccess:()=>q.invalidateQueries({queryKey:['doors']})})}
