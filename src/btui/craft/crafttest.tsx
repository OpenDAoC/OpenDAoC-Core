import { useEffect, useState } from 'react';
import { listen } from '@tauri-apps/api/event';
import { useClientStore } from '../../store/clientStore';

const key = Math.random().toString().substring(2, 7)
export const ReceiverComponent = () => {
  const messages = useClientStore((state) => state.messages);
  const setMessages  = useClientStore((state) => state.setMessages);

  
  const [numb, setNumber] = useState<string>("defaultnumb?? how.");
  useEffect(() => {
    setNumber(Math.random().toString().substring(2, 7));

    //customizeTauriWindow();
  }, []);

  useEffect(() => {

    if (messages.length === 0) return;
    const newMessage = messages[messages.length - 1];
    console.log(`Workaround received new message`, newMessage);
    console.log("numb is :" +  numb);
    console.log("key is :" + key);

  }, [messages]);
  useEffect(() => {
    // Function to handle the incoming data
    const handleDataReceived = (event: any) => {
      const nn = [...messages, event.payload];
      if (nn.length > 50) {
        nn.shift();
      }
      setMessages(nn);

      console.log('Data received:', event.payload);
      /*
      console.log("numb is :" +  numb);
      console.log("key is :" + key);*/
      // Here you can set state or perform actions based on the received data
    };

    // Setting up the event listener
    const unlisten = listen('mytest', handleDataReceived);

    // Cleanup function to remove the event listener when the component unmounts
    return () => {
      unlisten.then((unlistenFn) => unlistenFn());
    };
  }, []); // The empty dependency array ensures this effect runs only once upon mounting

  return (
    <div>
      <h2>Receiver Component. numb: {numb}</h2>
      <div>Key: {key}</div>
      {/* Render your UI based on received data */}
    </div>
  );
};